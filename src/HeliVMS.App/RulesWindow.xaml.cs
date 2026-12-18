using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HeliVMS.Alarms;
using HeliVMS.App.Services;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.App;

/// <summary>複合事件規則視窗（M62，§5.10）：規則編輯器——列示／新增／啟用切換／刪除，附內建樣本序列評估。</summary>
public partial class RulesWindow : Window
{
    private readonly SqliteStore _store;
    private readonly RuleRepository _rules;

    private readonly IoPortRepository _ioPorts;
    private readonly IoRuleRepository _ioRules;
    private readonly ChannelRepository _channels;
    private readonly IoRepository _io;
    private readonly ScheduledTaskRepository _taskRepo;

    /// <summary>
    /// 接點標籤用的來源名稱（模組名／攝影機名），由 <see cref="RefreshPortLabelSources"/> 一次填好。
    /// </summary>
    /// <remarks>
    /// 為什麼要標來源：ADAM-6250 的通道名固定是 <c>DI 1</c>／<c>DO 1</c>，兩顆模組的接點在規則下拉裡
    /// 就長得一模一樣；選錯一顆等於驅動錯的繼電器，而且事後只看規則清單也分不出來。攝影機端子的
    /// 名稱同樣可能重複（<c>di_i1</c>）。這裡把「模組名／攝影機名」放在最前面，一眼就能分辨。
    /// </remarks>
    private Dictionary<int, IoChannel> _ioChannelById = new();
    private Dictionary<int, string> _ioDeviceNames = new();
    private Dictionary<int, string> _channelNames = new();

    /// <summary>是否處於簡易（表單）模式；false＝進階（直接寫 JSON）。</summary>
    private bool _simpleMode = true;

    /// <summary>IO 連動規則變更後的回呼（讓執行中的監視器重建引擎，不必重啟軟體）。</summary>
    private readonly Action? _ioRulesChanged;

    /// <summary>複合事件規則變更後的回呼（讓執行期求值器重建，不必重啟軟體）。</summary>
    private readonly Action? _eventRulesChanged;

    /// <summary>手動執行一顆排程任務（回傳結果字串供狀態列顯示）；宿主由主視窗提供。</summary>
    private readonly Func<long, Task<string?>>? _runTaskNow;

    /// <summary>目前鎖存中的規則彙總（規則 Id → 頻道數）；宿主沒接時視為沒有鎖存狀態。</summary>
    private readonly Func<DateTime, IReadOnlyDictionary<int, int>>? _alarmCounts;

    /// <summary>手動確認整條規則；宿主沒接時確認鈕停用。</summary>
    private readonly Func<int, int>? _acknowledgeRule;

    /// <summary>手動確認全部規則；回傳清除筆數。</summary>
    private readonly Func<int>? _acknowledgeAll;

    /// <summary>
    /// 任務清單自動刷新（30 秒）：宿主在背景輪詢執行任務後，結果寫在資料庫的
    /// last_result——視窗開著不重讀的話，操作員看到的永遠是開窗那一刻的舊結果，
    /// 以為任務沒跑。只刷新清單，不動編輯面板裡正在輸入的欄位。
    /// </summary>
    private readonly System.Windows.Threading.DispatcherTimer _taskRefreshTimer;

    /// <summary>正在編輯的複合事件規則 Id；null＝新增模式。</summary>
    private int? _editingRuleId;

    /// <summary>正在編輯的 IO 連動規則 Id；null＝新增模式。</summary>
    private long? _editingIoRuleId;

    /// <summary>正在編輯的排程任務 Id；null＝新增模式。</summary>
    private long? _editingTaskId;

    /// <summary>簡易表單的附加條件列（主條件之外的每一列各有一組控制項）。</summary>
    private sealed class ExtraConditionRow
    {
        public required StackPanel Root { get; init; }

        public required ComboBox EventCombo { get; init; }

        public required ComboBox ChannelCombo { get; init; }

        public required CheckBox CountCheck { get; init; }

        public required TextBox CountBox { get; init; }

        public required TextBox SecondsBox { get; init; }
    }

    private readonly List<ExtraConditionRow> _extraConditions = new();

    /// <summary>每週排程格線（對齊 QCV8001 7x24 週排程）：7 天 × 24 小時的核取格。</summary>
    private readonly CheckBox[,] _weekChecks =
        new CheckBox[RuleWeekSchedulePredicate.DayCount, RuleWeekSchedulePredicate.HoursPerDay];

    private readonly TextBlock[] _weekDayLabels = new TextBlock[RuleWeekSchedulePredicate.DayCount];

    private sealed class RuleRowViewModel
    {
        public required AiRuleRecord Rule { get; init; }

        public int ActiveCount { get; init; }

        public string Name => Rule.Name;

        public string EnabledText => Rule.Enabled ? Localizer.T("Rules.Enabled") : Localizer.T("Rules.Disabled");

        public string EnabledColor => Rule.Enabled ? "#8AE08A" : "#E0B0B0";

        public string ExpressionSummary => RuleExpressionBuilder.DescribeExpression(Rule.ExpressionJson);

        public string ActionsSummary => RuleExpressionBuilder.DescribeActions(Rule.ActionsJson);

        public bool AckEnabled => ActiveCount > 0;

        public string AckText => Localizer.T("Rules.Ack");

        public string AlarmStateText => ActiveCount > 0
            ? string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                Localizer.T("Rules.AlarmLatchedCount"),
                ActiveCount)
            : string.Empty;

        public string AlarmStateColor => ActiveCount > 0 ? "#FFB74D" : "#9FB8D8";

        public string ToggleText => Rule.Enabled ? Localizer.T("Rules.Disabled") : Localizer.T("Rules.Enabled");

        public string EditText => Localizer.T("Rules.Edit");

        public string DeleteText => Localizer.T("Rules.Delete");
    }

    public RulesWindow(
        SqliteStore store,
        Action? ioRulesChanged = null,
        Action? eventRulesChanged = null,
        Func<long, Task<string?>>? runTaskNow = null,
        Func<DateTime, IReadOnlyDictionary<int, int>>? alarmCounts = null,
        Func<int, int>? acknowledgeRule = null,
        Func<int>? acknowledgeAll = null)
    {
        _store = store;
        _rules = new RuleRepository(store);
        _ioPorts = new IoPortRepository(store);
        _ioRules = new IoRuleRepository(store);
        _channels = new ChannelRepository(store);
        _io = new IoRepository(store);
        _taskRepo = new ScheduledTaskRepository(store);
        _ioRulesChanged = ioRulesChanged;
        _eventRulesChanged = eventRulesChanged;
        _runTaskNow = runTaskNow;
        _alarmCounts = alarmCounts;
        _acknowledgeRule = acknowledgeRule;
        _acknowledgeAll = acknowledgeAll;
        InitializeComponent();
        BuildWeekScheduleGrid();

        _taskRefreshTimer = new System.Windows.Threading.DispatcherTimer(
            TimeSpan.FromSeconds(30), System.Windows.Threading.DispatcherPriority.Background,
            (_, _) => { RefreshTasks(); RefreshAlarmStates(); }, Dispatcher);
        _taskRefreshTimer.Start();
        ApplyI18n();
        ReloadIoRuleChoices();
        RefreshIoRules();
        ReloadTaskChannels();
        RefreshTasks();
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e) => Close();

    /// <summary>Esc 關閉視窗（無邊框最大化視窗必備的出路）。</summary>
    private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _taskRefreshTimer.Stop();
    }

    private void ApplyI18n()
    {
        Title = Localizer.T("Rules.Title");
        RulesDescText.Text = Localizer.T("Rules.Desc");
        RulesAddToggleButton.Content = Localizer.T("Rules.AddToggle");
        RulesAddToggleButton.ToolTip = Localizer.T("Rules.AddToggleTip");
        RulesRefreshButton.Content = Localizer.T("Rules.Refresh");
        RulesRefreshButton.ToolTip = Localizer.T("Rules.RefreshTip");
        RulesNameLabel.Text = Localizer.T("Rules.Name");
        RulesEnabledBox.Content = Localizer.T("Rules.Enable");
        RulesEnabledBox.ToolTip = Localizer.T("Rules.EnableTip");
        RulesExprLabel.Text = Localizer.T("Rules.ExprLabel");
        RulesActionsLabel.Text = Localizer.T("Rules.ActionsLabel");
        RulesConfirmButton.Content = Localizer.T("Rules.Confirm");
        RulesConfirmButton.ToolTip = Localizer.T("Rules.ConfirmTip");
        RulesCancelButton.Content = Localizer.T("Rules.Cancel");
        RulesCancelButton.ToolTip = Localizer.T("Rules.CancelTip");
        RulesColName.Header = Localizer.T("Rules.ColName");
        RulesColState.Header = Localizer.T("Rules.ColState");
        RulesColAlarm.Header = Localizer.T("Rules.ColAlarm");
        RulesColExpr.Header = Localizer.T("Rules.ColExpr");
        RulesColActions.Header = Localizer.T("Rules.ColActions");
        RulesAckAllButton.Content = Localizer.T("Rules.AckAll");
        RulesAckAllButton.ToolTip = Localizer.T("Rules.AckAllTip");
        RulesAckAllButton.IsEnabled = _acknowledgeAll is not null;
        RulesEvalHeaderText.Text = Localizer.T("Rules.EvalHeader");

        // IO 連動（接點在設定中心 → IO 登記；這裡只設定觸發後做什麼）。
        // 四段式表單：觸發 → 動作 → 輸出與復歸 → 連動，各段有自己的小標。
        IoRulesHeaderText.Text = Localizer.T("Rules.IoHeader");
        IoRuleTriggerSectionText.Text = Localizer.T("Rules.IoTriggerSection");
        IoRuleActionSectionText.Text = Localizer.T("Rules.IoActionSection");
        IoRuleOutputSectionText.Text = Localizer.T("Rules.IoOutputSection");
        IoRuleLinkSectionText.Text = Localizer.T("Rules.IoLinkSection");
        IoRuleSoundLabel.Text = Localizer.T("Rules.IoSoundLabel");
        IoRulesAddToggleButton.Content = Localizer.T("Rules.IoAddToggle");
        IoRulesAddToggleButton.ToolTip = Localizer.T("Rules.IoAddToggleTip");
        IoRulesRefreshButton.Content = Localizer.T("Rules.IoRefresh");
        IoRulesRefreshButton.ToolTip = Localizer.T("Rules.IoRefreshTip");
        IoRuleInputLabel.Text = Localizer.T("Rules.IoInputLabel");
        IoRuleActionLabel.Text = Localizer.T("Rules.IoActionLabel");
        IoRuleActionAlarmItem.Content = Localizer.T("Rules.IoActionAlarm");
        IoRuleActionDoItem.Content = Localizer.T("Rules.IoActionDo");
        IoRuleEnabledBox.Content = Localizer.T("Rules.Enable");
        IoRuleEnabledBox.ToolTip = Localizer.T("Rules.IoEnableTip");
        IoRuleTargetLabel.Text = Localizer.T("Rules.IoTargetLabel");
        IoRuleRetriggerLabel.Text = Localizer.T("Rules.IoRetriggerLabel");
        IoRuleOutputSecLabel.Text = Localizer.T("Rules.IoOutputSecLabel");
        IoRuleOutputSecBox.ToolTip = Localizer.T("Rules.IoOutputSecTip");
        IoRuleResetLabel.Text = Localizer.T("Rules.IoResetLabel");
        IoRuleResetBox.ToolTip = Localizer.T("Rules.IoResetTip");
        IoRuleLinkLabel.Text = Localizer.T("Rules.IoLinkLabel");
        IoRuleFullscreenBox.Content = Localizer.T("Rules.IoFullscreen");
        IoRuleSnapshotBox.Content = Localizer.T("Rules.IoSnapshot");
        IoRuleMapBox.Content = Localizer.T("Rules.IoMap");
        IoRuleSoundBox.ToolTip = Localizer.T("Rules.IoSoundTip");
        IoRuleSoundBrowseButton.Content = Localizer.T("Talk.Browse");
        IoRuleConfirmButton.Content = Localizer.T("Rules.Confirm");
        IoRuleConfirmButton.ToolTip = Localizer.T("Rules.ConfirmTip");
        IoRuleCancelButton.Content = Localizer.T("Rules.Cancel");
        IoRuleColInput.Header = Localizer.T("Rules.IoColInput");
        IoRuleColAction.Header = Localizer.T("Rules.IoColAction");
        IoRuleColRetrigger.Header = Localizer.T("Rules.IoColRetrigger");
        IoRuleColState.Header = Localizer.T("Rules.IoColState");
        IoRuleColOps.Header = Localizer.T("Rules.IoColOps");

        // 簡易／進階模式與簡易表單。
        RulesModeLabel.Text = Localizer.T("Rules.ModeLabel");
        RulesModeSimple.Content = Localizer.T("Rules.ModeSimple");
        RulesModeAdvanced.Content = Localizer.T("Rules.ModeAdvanced");
        RulesSimpleEventLabel.Text = Localizer.T("Rules.SimpleEvent");
        RulesSimpleChannelLabel.Text = Localizer.T("Rules.SimpleChannel");
        RulesSimpleCountCheck.Content = Localizer.T("Rules.SimpleCount");
        RulesSimpleCountWithinLabel.Text = Localizer.T("Rules.SimpleCountWithin");
        RulesSimpleSecondsUnit.Text = Localizer.T("Rules.SimpleSecondsUnit");
        RulesSimpleTimeCheck.Content = Localizer.T("Rules.SimpleTime");
        RulesSimpleSeverityLabel.Text = Localizer.T("Rules.SimpleSeverity");
        RulesSimpleTagLabel.Text = Localizer.T("Rules.SimpleTag");
        RulesSimpleNotifyCheck.Content = Localizer.T("Rules.SimpleNotify");
        RulesTabEvents.Header = Localizer.T("Rules.TabEvents");
        RulesTabIo.Header = Localizer.T("Rules.TabIo");
        RulesTabTasks.Header = Localizer.T("Rules.TabTasks");
        RulesSupportHintText.Text = Localizer.T("Rules.SupportHint");
        RulesSimpleMatchModeLabel.Text = Localizer.T("Rules.SimpleMatchMode");
        RulesSimpleAddConditionButton.Content = Localizer.T("Rules.SimpleAddCondition");
        RulesSimpleCommentLabel.Text = Localizer.T("Rules.SimpleComment");
        RulesSimpleCommentBox.ToolTip = Localizer.T("Rules.SimpleCommentTip");
        RulesSimpleSeverityHintText.Text = Localizer.T("Rules.SimpleSeverityHint");
        RulesSimpleWeekCheck.Content = Localizer.T("Rules.SimpleWeekSchedule");
        RulesSimpleWeekCheck.ToolTip = Localizer.T("Rules.SimpleWeekHint");
        RulesSimpleWeekHintText.Text = Localizer.T("Rules.SimpleWeekHint");
        RulesSimpleResetCheck.Content = Localizer.T("Rules.SimpleReset");
        RulesSimpleResetCheck.ToolTip = Localizer.T("Rules.SimpleResetTip");
        RulesSimpleResetValueBox.ToolTip = Localizer.T("Rules.SimpleResetTip");
        RulesSimpleResetHintText.Text = Localizer.T("Rules.SimpleResetHint");
        RulesSimpleResetUnitCombo.Items.Clear();
        RulesSimpleResetUnitCombo.Items.Add(new ComboBoxItem
        {
            Content = Localizer.T("Rules.SimpleResetUnitSeconds"),
            Tag = RuleResetTime.UnitSeconds,
        });
        RulesSimpleResetUnitCombo.Items.Add(new ComboBoxItem
        {
            Content = Localizer.T("Rules.SimpleResetUnitMinutes"),
            Tag = RuleResetTime.UnitMinutes,
        });
        RulesSimpleResetUnitCombo.Items.Add(new ComboBoxItem
        {
            Content = Localizer.T("Rules.SimpleResetUnitHours"),
            Tag = RuleResetTime.UnitHours,
        });
        RulesSimpleResetUnitCombo.Items.Add(new ComboBoxItem
        {
            Content = Localizer.T("Rules.SimpleResetUnitDays"),
            Tag = RuleResetTime.UnitDays,
        });
        RulesSimpleResetUnitCombo.SelectedIndex = 0;
        string[] weekDayKeys =
        [
            "Rules.WeekDay0", "Rules.WeekDay1", "Rules.WeekDay2", "Rules.WeekDay3",
            "Rules.WeekDay4", "Rules.WeekDay5", "Rules.WeekDay6",
        ];
        for (var day = 0; day < _weekDayLabels.Length; day++)
        {
            _weekDayLabels[day].Text = Localizer.T(weekDayKeys[day]);
        }

        RulesSimpleSeverityCombo.Items.Clear();
        foreach (var severity in RuleSeverity.All)
        {
            RulesSimpleSeverityCombo.Items.Add(severity);
        }
        RulesSimpleSeverityCombo.SelectedIndex = 1;

        RulesSimpleMatchModeCombo.Items.Clear();
        RulesSimpleMatchModeCombo.Items.Add(new ComboBoxItem
        {
            Content = Localizer.T("Rules.SimpleMatchAll"),
            Tag = RuleMatchMode.All,
        });
        RulesSimpleMatchModeCombo.Items.Add(new ComboBoxItem
        {
            Content = Localizer.T("Rules.SimpleMatchAny"),
            Tag = RuleMatchMode.Any,
        });
        RulesSimpleMatchModeCombo.SelectedIndex = 0;

        PopulateEventCombo(RulesSimpleEventCombo);
        ReloadSimpleChannels();

        // Scheduled maintenance tasks (reboot / snapshot / reconnect).
        TasksHeaderText.Text = Localizer.T("Tasks.Header");
        TasksAddToggleButton.Content = Localizer.T("Tasks.AddToggle");
        TasksAddToggleButton.ToolTip = Localizer.T("Tasks.AddToggleTip");
        TasksRefreshButton.Content = Localizer.T("Tasks.Refresh");
        TasksRefreshButton.ToolTip = Localizer.T("Tasks.RefreshTip");
        TaskNameLabel.Text = Localizer.T("Tasks.NameLabel");
        TaskKindLabel.Text = Localizer.T("Tasks.KindLabel");
        TaskKindRebootItem.Content = Localizer.T("Tasks.KindReboot");
        TaskKindSnapshotItem.Content = Localizer.T("Tasks.KindSnapshot");
        TaskKindReconnectItem.Content = Localizer.T("Tasks.KindReconnect");
        TaskKindRestartAppItem.Content = Localizer.T("Tasks.KindRestartApp");
        TaskEnabledBox.Content = Localizer.T("Tasks.Enable");
        TaskEnabledBox.ToolTip = Localizer.T("Tasks.EnableTip");
        TaskSchedLabel.Text = Localizer.T("Tasks.SchedLabel");
        TaskSchedDailyItem.Content = Localizer.T("Tasks.SchedDaily");
        TaskSchedWeeklyItem.Content = Localizer.T("Tasks.SchedWeekly");
        TaskSchedIntervalItem.Content = Localizer.T("Tasks.SchedInterval");
        TaskTimeLabel.Text = Localizer.T("Tasks.TimeLabel");
        TaskTimeBox.ToolTip = Localizer.T("Tasks.TimeTip");
        TaskIntervalLabel.Text = Localizer.T("Tasks.IntervalLabel");
        TaskIntervalUnit.Text = Localizer.T("Tasks.IntervalUnit");
        TaskChannelLabel.Text = Localizer.T("Tasks.ChannelLabel");
        TaskWeekdayLabel.Text = Localizer.T("Tasks.WeekdayLabel");
        TaskDow0.Content = Localizer.T("Tasks.Dow0");
        TaskDow1.Content = Localizer.T("Tasks.Dow1");
        TaskDow2.Content = Localizer.T("Tasks.Dow2");
        TaskDow3.Content = Localizer.T("Tasks.Dow3");
        TaskDow4.Content = Localizer.T("Tasks.Dow4");
        TaskDow5.Content = Localizer.T("Tasks.Dow5");
        TaskDow6.Content = Localizer.T("Tasks.Dow6");
        TaskConfirmButton.Content = Localizer.T("Tasks.Confirm");
        TaskConfirmButton.ToolTip = Localizer.T("Tasks.ConfirmTip");
        TaskCancelButton.Content = Localizer.T("Tasks.Cancel");
        TaskColName.Header = Localizer.T("Tasks.ColName");
        TaskColKind.Header = Localizer.T("Tasks.ColKind");
        TaskColSchedule.Header = Localizer.T("Tasks.ColSchedule");
        TaskColLastRun.Header = Localizer.T("Tasks.ColLastRun");
        TaskColState.Header = Localizer.T("Tasks.ColState");
        TaskColOps.Header = Localizer.T("Tasks.ColOps");

        TaskKindCombo.SelectedIndex = 0;
        TaskSchedCombo.SelectedIndex = 0;
        TaskDow0.IsChecked = true;
        TaskDow1.IsChecked = true;
        TaskDow2.IsChecked = true;
        TaskDow3.IsChecked = true;
        TaskDow4.IsChecked = true;
        TaskDow5.IsChecked = true;
        TaskDow6.IsChecked = true;
    }

    private void ReloadSimpleChannels()
    {
        PopulateChannelCombo(RulesSimpleChannelCombo);
    }

    private static void PopulateEventCombo(ComboBox combo)
    {
        combo.Items.Clear();
        foreach (var type in EventTypeText.KnownTypes)
        {
            combo.Items.Add(new ComboBoxItem { Content = EventTypeText.Label(type), Tag = type });
        }

        combo.SelectedIndex = 0;
    }

    private void PopulateChannelCombo(ComboBox combo)
    {
        combo.Items.Clear();
        combo.Items.Add(new ComboBoxItem
        {
            Content = Localizer.T("Rules.SimpleAnyChannel"),
            Tag = null,
        });
        foreach (var channel in _channels.List())
        {
            combo.Items.Add(new ComboBoxItem
            {
                Content = $"#{channel.Id} ({channel.Name})",
                Tag = channel.Id,
            });
        }
        combo.SelectedIndex = 0;
    }

    private static void SelectComboItem(ComboBox combo, object? value)
    {
        for (var i = 0; i < combo.Items.Count; i++)
        {
            if (Equals(combo.Items[i], value))
            {
                combo.SelectedIndex = i;
                return;
            }
        }

        combo.SelectedIndex = combo.Items.Count > 0 ? 0 : -1;
    }

    private void OnSimpleAddConditionClicked(object sender, RoutedEventArgs e)
    {
        AddExtraCondition(null);
    }

    private void OnSimpleRemoveConditionClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ExtraConditionRow row })
        {
            _extraConditions.Remove(row);
            RulesSimpleExtraConditionsPanel.Children.Remove(row.Root);
        }
    }

    private void AddExtraCondition(RuleConditionForm? initial)
    {
        var eventCombo = new ComboBox { Width = 170 };
        PopulateEventCombo(eventCombo);
        var channelCombo = new ComboBox { Width = 170, Margin = new Thickness(8, 0, 0, 0) };
        PopulateChannelCombo(channelCombo);
        var countCheck = new CheckBox
        {
            Content = Localizer.T("Rules.SimpleCount"),
            Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
        };
        var countBox = new TextBox
        {
            Width = 46,
            Margin = new Thickness(6, 0, 0, 0),
            Text = "3",
            Foreground = Brushes.Black,
        };
        var withinLabel = new TextBlock
        {
            Text = Localizer.T("Rules.SimpleCountWithin"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0),
            FontSize = 11,
        };
        withinLabel.SetResourceReference(TextBlock.ForegroundProperty, "Brand.TextDim");
        var secondsBox = new TextBox
        {
            Width = 46,
            Margin = new Thickness(6, 0, 0, 0),
            Text = "60",
            Foreground = Brushes.Black,
        };
        var unit = new TextBlock
        {
            Text = Localizer.T("Rules.SimpleSecondsUnit"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 0, 0),
            FontSize = 11,
        };
        unit.SetResourceReference(TextBlock.ForegroundProperty, "Brand.TextDim");

        var root = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 8, 0, 0),
        };
        root.Children.Add(eventCombo);
        root.Children.Add(channelCombo);
        root.Children.Add(countCheck);
        root.Children.Add(countBox);
        root.Children.Add(withinLabel);
        root.Children.Add(secondsBox);
        root.Children.Add(unit);

        var row = new ExtraConditionRow
        {
            Root = root,
            EventCombo = eventCombo,
            ChannelCombo = channelCombo,
            CountCheck = countCheck,
            CountBox = countBox,
            SecondsBox = secondsBox,
        };

        if (initial is not null)
        {
            var culture = System.Globalization.CultureInfo.InvariantCulture;
            SelectComboByTag(eventCombo, initial.EventType);
            SelectComboByTag(channelCombo, initial.ChannelId);
            if (initial.CountAtLeast is int atLeast)
            {
                countCheck.IsChecked = true;
                countBox.Text = atLeast.ToString(culture);
                secondsBox.Text = (initial.CountSeconds ?? 60).ToString(culture);
            }
        }

        var remove = new Button
        {
            Content = Localizer.T("Rules.SimpleRemoveCondition"),
            Foreground = Brushes.White,
            Background = new SolidColorBrush(Color.FromRgb(0x7A, 0x3A, 0x3A)),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(12, 0, 0, 0),
            Tag = row,
        };
        remove.Click += OnSimpleRemoveConditionClicked;
        root.Children.Add(remove);

        _extraConditions.Add(row);
        RulesSimpleExtraConditionsPanel.Children.Add(root);
    }

    private void ClearExtraConditions()
    {
        _extraConditions.Clear();
        RulesSimpleExtraConditionsPanel.Children.Clear();
    }

    /// <summary>
    /// 建出每週排程格線：列＝週日到週六，欄＝00..23 時（與 QCV8001 AlarmSchedule 同一佈局）。
    /// </summary>
    private void BuildWeekScheduleGrid()
    {
        var grid = new Grid();
        for (var column = 0; column < RuleWeekSchedulePredicate.HoursPerDay + 1; column++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = column == 0 ? GridLength.Auto : new GridLength(20),
            });
        }

        for (var row = 0; row < RuleWeekSchedulePredicate.DayCount + 1; row++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        for (var hour = 0; hour < RuleWeekSchedulePredicate.HoursPerDay; hour++)
        {
            var header = new TextBlock
            {
                Text = hour.ToString("00", System.Globalization.CultureInfo.InvariantCulture),
                FontSize = 9,
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = new SolidColorBrush(Color.FromRgb(0x9F, 0xB8, 0xD8)),
            };
            Grid.SetRow(header, 0);
            Grid.SetColumn(header, hour + 1);
            grid.Children.Add(header);
        }

        for (var day = 0; day < RuleWeekSchedulePredicate.DayCount; day++)
        {
            var label = new TextBlock
            {
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 11,
                Margin = new Thickness(0, 0, 4, 0),
            };
            _weekDayLabels[day] = label;
            Grid.SetRow(label, day + 1);
            Grid.SetColumn(label, 0);
            grid.Children.Add(label);

            for (var hour = 0; hour < RuleWeekSchedulePredicate.HoursPerDay; hour++)
            {
                var cell = new CheckBox
                {
                    Width = 16,
                    Height = 16,
                    Margin = new Thickness(1),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                _weekChecks[day, hour] = cell;
                Grid.SetRow(cell, day + 1);
                Grid.SetColumn(cell, hour + 1);
                grid.Children.Add(cell);
            }
        }

        RulesSimpleWeekPanel.Children.Add(grid);
    }

    private void OnSimpleWeekToggled(object sender, RoutedEventArgs e)
    {
        if (RulesSimpleWeekPanel is null || RulesSimpleWeekCheck is null)
        {
            return;
        }

        RulesSimpleWeekPanel.Visibility = RulesSimpleWeekCheck.IsChecked == true
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    /// <summary>讀出 7x24 每週排程；未勾選時回 null（規則沒有週排程閘）。</summary>
    private int[]? ReadWeekSchedule()
    {
        if (RulesSimpleWeekCheck.IsChecked != true)
        {
            return null;
        }

        var hours = new int[RuleWeekSchedulePredicate.DayCount];
        for (var day = 0; day < RuleWeekSchedulePredicate.DayCount; day++)
        {
            var mask = 0;
            for (var hour = 0; hour < RuleWeekSchedulePredicate.HoursPerDay; hour++)
            {
                if (_weekChecks[day, hour].IsChecked == true)
                {
                    mask |= 1 << hour;
                }
            }

            hours[day] = mask;
        }

        return hours;
    }

    /// <summary>把規則的 7x24 遮罩載回格線；null＝清空並取消勾選。</summary>
    private void SetWeekSchedule(int[]? hours)
    {
        var has = hours is { Length: RuleWeekSchedulePredicate.DayCount };
        RulesSimpleWeekCheck.IsChecked = has;
        RulesSimpleWeekPanel.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        for (var day = 0; day < RuleWeekSchedulePredicate.DayCount; day++)
        {
            for (var hour = 0; hour < RuleWeekSchedulePredicate.HoursPerDay; hour++)
            {
                _weekChecks[day, hour].IsChecked =
                    has && (hours![day] & (1 << hour)) != 0;
            }
        }
    }

    /// <summary>把規則的 ResetTime 載回表單；null＝取消勾選並回到 QCV8001 預設值 5 秒。</summary>
    private void SetSimpleReset(RuleResetSetting? reset)
    {
        RulesSimpleResetCheck.IsChecked = reset is not null;
        RulesSimpleResetValueBox.Text = (reset?.Value ?? 5).ToString(
            System.Globalization.CultureInfo.InvariantCulture);
        SelectComboByTag(
            RulesSimpleResetUnitCombo,
            reset?.Unit ?? RuleResetTime.UnitSeconds);
    }

    private static RuleConditionForm ReadCondition(
        ComboBox eventCombo,
        ComboBox channelCombo,
        CheckBox countCheck,
        TextBox countBox,
        TextBox secondsBox)
    {
        var eventType = (eventCombo.SelectedItem as ComboBoxItem)?.Tag as string
            ?? EventTypeText.KnownTypes[0];
        var channel = (channelCombo.SelectedItem as ComboBoxItem)?.Tag as int?;
        var atLeast = countCheck.IsChecked == true
            ? int.TryParse(countBox.Text.Trim(), out var n) && n > 1 ? n : 2
            : (int?)null;
        var seconds = int.TryParse(secondsBox.Text.Trim(), out var s) && s > 0 ? s : 60;
        return new RuleConditionForm(eventType, channel, atLeast, seconds);
    }

    private List<RuleConditionForm> CollectSimpleConditions()
    {
        var conditions = new List<RuleConditionForm>
        {
            ReadCondition(
                RulesSimpleEventCombo,
                RulesSimpleChannelCombo,
                RulesSimpleCountCheck,
                RulesSimpleCountBox,
                RulesSimpleSecondsBox),
        };
        foreach (var row in _extraConditions)
        {
            conditions.Add(ReadCondition(row.EventCombo, row.ChannelCombo, row.CountCheck, row.CountBox, row.SecondsBox));
        }

        return conditions;
    }

    private RuleMatchMode SelectedMatchMode =>
        (RulesSimpleMatchModeCombo.SelectedItem as ComboBoxItem)?.Tag is RuleMatchMode mode
            ? mode
            : RuleMatchMode.All;

    private void SelectMatchMode(RuleMatchMode mode)
    {
        for (var i = 0; i < RulesSimpleMatchModeCombo.Items.Count; i++)
        {
            if (RulesSimpleMatchModeCombo.Items[i] is ComboBoxItem item && Equals(item.Tag, mode))
            {
                RulesSimpleMatchModeCombo.SelectedIndex = i;
                return;
            }
        }

        RulesSimpleMatchModeCombo.SelectedIndex = 0;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Refresh();
        ReloadIoRuleChoices();
        RefreshIoRules();
    }

    private void Refresh()
    {
        var counts = _alarmCounts?.Invoke(DateTime.UtcNow) ?? new Dictionary<int, int>();
        var rows = _rules.List()
            .Select(r => new RuleRowViewModel { Rule = r, ActiveCount = counts.GetValueOrDefault(r.Id) })
            .ToList();
        RulesList.ItemsSource = rows;
        RulesStatusText.Text = string.Format(Localizer.T("Rules.StatusCount"), rows.Count, rows.Count(x => x.Rule.Enabled));
        Eval();
    }

    /// <summary>只更新鎖存欄（30 秒計時器與確認後用），不重建求值器也不重跑樣本。</summary>
    private void RefreshAlarmStates()
    {
        if (RulesList.ItemsSource is not IEnumerable<RuleRowViewModel> current)
        {
            return;
        }

        var counts = _alarmCounts?.Invoke(DateTime.UtcNow) ?? new Dictionary<int, int>();
        RulesList.ItemsSource = current
            .Select(row => new RuleRowViewModel { Rule = row.Rule, ActiveCount = counts.GetValueOrDefault(row.Rule.Id) })
            .ToList();
    }

    private void OnAckRuleClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: RuleRowViewModel row })
        {
            return;
        }

        var cleared = _acknowledgeRule?.Invoke(row.Rule.Id) ?? 0;
        RulesStatusText.Text = string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            Localizer.T("Rules.AckResult"),
            cleared);
        RefreshAlarmStates();
    }

    private void OnAckAllClicked(object sender, RoutedEventArgs e)
    {
        var cleared = _acknowledgeAll?.Invoke() ?? 0;
        RulesStatusText.Text = string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            Localizer.T("Rules.AckResult"),
            cleared);
        RefreshAlarmStates();
    }

    private void Eval()
    {
        var eval = new RuleEvaluator(_rules.ListEnabled());
        var start = DateTime.UtcNow;
        var lines = new List<string>();
        var events = new (DateTime At, string Type)[]
        {
            (start.AddSeconds(0), "motion"),
            (start.AddSeconds(5), "ai_intrusion"),
            (start.AddSeconds(10), "offline"),
            (start.AddSeconds(20), "motion"),
            (start.AddSeconds(25), "motion"),
        };

        foreach (var (at, type) in events)
        {
            var evt = new AlarmEventRecord
            {
                StartUtc = at,
                EventType = type,
                ChannelId = 1,
            };
            foreach (var hit in eval.Feed(evt))
            {
                var prefix = RuleExpressionBuilder.BuildDetailPrefix(hit.Actions);
                lines.Add($"RULE_MATCH:{hit.Name} @ t+{evt.StartUtc.Subtract(start).TotalSeconds:F0}s" +
                    (string.IsNullOrEmpty(prefix) ? string.Empty : $" ({prefix})"));
            }
        }

        RulesEvalText.Text = lines.Count == 0 ? Localizer.T("Rules.EvalNone") : string.Join("\n", lines);
    }

    /// <summary>依 Tag 選下拉項目（物件類型／頻道／接點）；找不到退回第一個。</summary>
    private static void SelectComboByTag(System.Windows.Controls.ComboBox combo, object? tag)
    {
        for (var i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is ComboBoxItem item && Equals(item.Tag, tag))
            {
                combo.SelectedIndex = i;
                return;
            }
        }

        combo.SelectedIndex = combo.Items.Count > 0 ? 0 : -1;
    }

    /// <summary>
    /// 點「編輯」：把這條規則載回表單。
    /// 條件 JSON 解得回簡易形狀就回表單；解不回（any／not／巢狀等進阶形狀）
    /// 就進階 JSON 原樣顯示——硬解會把規則改壞，寧可讓操作員看到原文。
    /// </summary>
    private void OnEditClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: RuleRowViewModel row })
        {
            return;
        }

        var rule = row.Rule;
        _editingRuleId = rule.Id;
        RulesNameBox.Text = rule.Name;
        RulesEnabledBox.IsChecked = rule.Enabled;
        RulesSimpleCountCheck.IsChecked = false;
        RulesSimpleTimeCheck.IsChecked = false;

        var form = RuleExpressionBuilder.TryParseExpression(rule.ExpressionJson);
        if (form is { } values)
        {
            var culture = System.Globalization.CultureInfo.InvariantCulture;
            _simpleMode = true;
            RulesModeCombo.SelectedItem = RulesModeSimple;
            SelectMatchMode(values.Mode);
            ClearExtraConditions();
            var first = values.Conditions.Count > 0
                ? values.Conditions[0]
                : new RuleConditionForm(values.EventType, values.ChannelId, values.CountAtLeast, values.CountSeconds);
            SelectComboByTag(RulesSimpleEventCombo, first.EventType);
            SelectComboByTag(RulesSimpleChannelCombo, first.ChannelId);
            if (first.CountAtLeast is int atLeast)
            {
                RulesSimpleCountCheck.IsChecked = true;
                RulesSimpleCountBox.Text = atLeast.ToString(culture);
                RulesSimpleSecondsBox.Text = (first.CountSeconds ?? 60).ToString(culture);
            }

            if (values.TimeStartHhmm is int start && values.TimeEndHhmm is int end)
            {
                RulesSimpleTimeCheck.IsChecked = true;
                RulesSimpleStartBox.Text = start.ToString(culture);
                RulesSimpleEndBox.Text = end.ToString(culture);
            }

            foreach (var condition in values.Conditions.Skip(1))
            {
                AddExtraCondition(condition);
            }

            SetWeekSchedule(values.WeekHours);

            var (severity, tag, notify, comment) = RuleExpressionBuilder.TryParseActions(rule.ActionsJson);
            SelectComboItem(
                RulesSimpleSeverityCombo,
                RuleExpressionBuilder.NormalizeSeverity(severity) ?? RuleSeverity.Warning);
            RulesSimpleTagBox.Text = tag ?? string.Empty;
            RulesSimpleNotifyCheck.IsChecked = notify;
            RulesSimpleCommentBox.Text = comment ?? string.Empty;
            SetSimpleReset(RuleExpressionBuilder.TryParseReset(rule.ActionsJson));
        }
        else
        {
            ClearExtraConditions();
            SetWeekSchedule(null);
            SetSimpleReset(null);
            RulesSimpleCommentBox.Clear();
            _simpleMode = false;
            RulesModeCombo.SelectedItem = RulesModeAdvanced;
            RulesExprBox.Text = rule.ExpressionJson;
            RulesActionsBox.Text = rule.ActionsJson;
        }

        RulesEditPanel.Visibility = Visibility.Visible;
    }

    private void OnAddToggleClicked(object sender, RoutedEventArgs e)
    {
        if (RulesEditPanel.Visibility != Visibility.Visible)
        {
            _editingRuleId = null;   // 開「新增」面板＝離開編輯模式，別把上一條的 Id 帶進來。
        }

        RulesEditPanel.Visibility = RulesEditPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    /// <summary>切換簡易（表單）／進階（JSON）：兩種模式寫同一份規則，操作員不必學 JSON。</summary>
    private void OnRulesModeChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (RulesSimplePanel is null || RulesAdvancedPanel is null)
        {
            return;   // InitializeComponent 建樹期間的第一次觸發。
        }

        _simpleMode = ReferenceEquals(RulesModeCombo.SelectedItem, RulesModeSimple);
        RulesSimplePanel.Visibility = _simpleMode ? Visibility.Visible : Visibility.Collapsed;
        RulesAdvancedPanel.Visibility = _simpleMode ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnAddConfirmed(object sender, RoutedEventArgs e)
    {
        try
        {
            var name = RulesNameBox.Text.Trim();
            string? expr;
            string? actions;

            if (_simpleMode)
            {
                var conditions = CollectSimpleConditions();
                var mode = SelectedMatchMode;
                if (!RuleExpressionBuilder.IsSatisfiableOnSingleEvent(conditions, mode))
                {
                    RulesStatusText.Text = Localizer.T("Rules.SimpleAllSameEvent");
                    return;
                }

                var timeStart = RulesSimpleTimeCheck.IsChecked == true && int.TryParse(RulesSimpleStartBox.Text.Trim(), out var t0) ? t0 : (int?)null;
                var timeEnd = RulesSimpleTimeCheck.IsChecked == true && int.TryParse(RulesSimpleEndBox.Text.Trim(), out var t1) ? t1 : (int?)null;
                var weekHours = ReadWeekSchedule();
                if (weekHours is not null && !RuleExpressionBuilder.IsValidWeekSchedule(weekHours))
                {
                    RulesStatusText.Text = Localizer.T("Rules.SimpleWeekEmpty");
                    return;
                }

                RuleResetSetting? reset = null;
                if (RulesSimpleResetCheck.IsChecked == true)
                {
                    var unit = (RulesSimpleResetUnitCombo.SelectedItem as ComboBoxItem)?.Tag is int selectedUnit
                        ? selectedUnit
                        : RuleResetTime.UnitSeconds;
                    if (!int.TryParse(RulesSimpleResetValueBox.Text.Trim(), out var resetValue)
                        || !RuleResetTime.IsValid(resetValue, unit))
                    {
                        RulesStatusText.Text = Localizer.T("Rules.SimpleResetInvalid");
                        return;
                    }

                    reset = new RuleResetSetting(resetValue, unit);
                }

                expr = RuleExpressionBuilder.BuildGroup(conditions, mode, timeStart, timeEnd, weekHours);
                actions = RuleExpressionBuilder.BuildActions(
                    RulesSimpleSeverityCombo.SelectedItem as string,
                    RulesSimpleTagBox.Text,
                    RulesSimpleNotifyCheck.IsChecked == true,
                    RulesSimpleCommentBox.Text,
                    reset);
            }
            else
            {
                expr = RulesExprBox.Text.Trim();
                actions = RulesActionsBox.Text.Trim();
            }

            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(expr))
            {
                RulesStatusText.Text = Localizer.T("Rules.NeedNameExpr");
                return;
            }

            if (RuleExpressionNode.Parse(expr) is null)
            {
                RulesStatusText.Text = Localizer.T("Rules.BadExpr");
                return;
            }

            var enabled = RulesEnabledBox.IsChecked == true;
            var wasEdit = _editingRuleId is not null;
            int ruleId;
            if (_editingRuleId is int editingRuleId)
            {
                // 編輯走 Update：刪掉重加會換 Id，稽核軌跡與清單就斷線了。
                _rules.Update(editingRuleId, name, expr!, actions!, enabled);
                ruleId = editingRuleId;
                _editingRuleId = null;
            }
            else
            {
                ruleId = _rules.Add(name, expr!, actions!, enabled);
            }

            RulesNameBox.Clear();
            RulesExprBox.Clear();
            RulesActionsBox.Clear();
            RulesSimpleCommentBox.Clear();
            ClearExtraConditions();
            SetWeekSchedule(null);
            SetSimpleReset(null);
            RulesEnabledBox.IsChecked = true;
            RulesEditPanel.Visibility = Visibility.Collapsed;
            Refresh();
            RulesStatusText.Text = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                Localizer.T(wasEdit ? "Rules.Updated" : "Rules.Added"),
                ruleId);
            _eventRulesChanged?.Invoke();
        }
        catch (Exception ex)
        {
            RulesStatusText.Text = string.Format(Localizer.T("Rules.AddFailed"), ex.Message);
        }
    }

    private void OnRefreshClicked(object sender, RoutedEventArgs e) => Refresh();

    private void OnToggleClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: RuleRowViewModel row })
        {
            _rules.SetEnabled(row.Rule.Id, !row.Rule.Enabled);
            Refresh();
        }

    _eventRulesChanged?.Invoke();
    }

    private void OnDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: RuleRowViewModel row })
        {
            _rules.Delete(row.Rule.Id);
            Refresh();
        }

    _eventRulesChanged?.Invoke();
    }

    // ── IO 連動（io_rules）：接點在設定中心 → IO 登記，這裡只設定觸發後做什麼。
    // 對照 Home Assistant 的分工：裝置／實體（這裡的「接點」）與自動化（這裡的「連動」）分離，
    // 才不會出現「接點設定頁兼管規則」的雙頭馬車。
    private sealed class IoRuleRowViewModel
    {
        public required IoRuleRecord Rule { get; init; }

        public required string InputText { get; init; }

        public required string ActionText { get; init; }

        public string RetriggerText => Rule.RetriggerSec.ToString(System.Globalization.CultureInfo.InvariantCulture);

        public string EnabledText => Rule.Enabled ? Localizer.T("Rules.Enabled") : Localizer.T("Rules.Disabled");

        public string EnabledColor => Rule.Enabled ? "#8AE08A" : "#E0B0B0";

        public string ToggleText => Rule.Enabled ? Localizer.T("Rules.Disabled") : Localizer.T("Rules.Enabled");

        public string EditText => Localizer.T("Rules.Edit");

        public string DeleteText => Localizer.T("Rules.Delete");
    }

    private void ReloadIoRuleChoices()
    {
        RefreshPortLabelSources();
        var ports = _ioPorts.List();

        // 只列登記過的接點：沒登記的端子在這裡選不到，規則才不會指向不存在的硬體。
        IoRuleInputCombo.Items.Clear();
        foreach (var port in ports.Where(p => p.Kind == IoPortKind.Di))
        {
            IoRuleInputCombo.Items.Add(new ComboBoxItem
            {
                Content = DescribePort(port),
                Tag = port.Id,
            });
        }

        IoRuleOutputCombo.Items.Clear();
        foreach (var port in ports.Where(p => p.Kind == IoPortKind.Do))
        {
            IoRuleOutputCombo.Items.Add(new ComboBoxItem
            {
                Content = DescribePort(port),
                Tag = port.Id,
            });
        }

        // 連動攝影機：觸發時把該台帶到監看牆上（或展開單畫面）。
        IoRuleLinkCombo.Items.Clear();
        IoRuleLinkCombo.Items.Add(new ComboBoxItem
        {
            Content = Localizer.T("Rules.IoLinkNone"),
            Tag = null,
        });
        foreach (var channel in _channels.List())
        {
            IoRuleLinkCombo.Items.Add(new ComboBoxItem
            {
                Content = $"#{channel.Id} ({channel.Name})",
                Tag = channel.Id,
            });
        }
        IoRuleLinkCombo.SelectedIndex = 0;
    }

    /// <summary>把接點標籤需要的來源名稱一次讀齊（模組清單／通道清單／攝影機清單各一次查詢）。</summary>
    private void RefreshPortLabelSources()
    {
        _ioDeviceNames = _io.ListDevices().ToDictionary(d => d.Id, d => d.Name);
        _ioChannelById = _io.ListChannels().ToDictionary(c => c.Id);
        _channelNames = _channels.List().ToDictionary(c => c.Id, c => c.Name);
    }

    /// <summary>
    /// 接點在規則下拉與規則清單裡的名字，前面帶上它的來源。
    /// </summary>
    /// <remarks>
    /// 模組通道（<c>io_channel_id</c> 有值）顯示模組名，攝影機端子顯示攝影機名；兩者都可能重名，
    /// 只寫 <c>DI#1 di_i1</c> 時操作員無法分辨自己選的是哪一顆模組／哪一台攝影機。
    /// 拼字串只有一份實作（<see cref="IoContactLabel"/>），規則、地圖與地圖設定頁才不會漂移。
    /// </remarks>
    private string DescribePort(IoPortRecord port)
    {
        var kind = port.Kind == IoPortKind.Di ? "DI" : "DO";

        if (port.IoChannelId is int ioChannelId
            && _ioChannelById.TryGetValue(ioChannelId, out var ioChannel))
        {
            return IoContactLabel.ModuleChannel(
                ioChannel.Name,
                _ioDeviceNames.GetValueOrDefault(ioChannel.DeviceId),
                ioChannel.DeviceId);
        }

        var camera = port.ChannelId > 0 && _channelNames.TryGetValue(port.ChannelId, out var name)
            ? name
            : null;
        return IoContactLabel.Port(kind, port.Number, port.Name, camera);
    }

    private void RefreshIoRules()
    {
        RefreshPortLabelSources();
        var portById = _ioPorts.List().ToDictionary(p => p.Id);
        var rows = _ioRules.List().Select(r =>
        {
            var input = portById.TryGetValue(r.InputPortId, out var p) ? DescribePort(p) : $"#{r.InputPortId}";
            var action = r.ActionKind == IoActionKind.Alarm
                ? string.Format(System.Globalization.CultureInfo.InvariantCulture, Localizer.T("Rules.IoActionAlarm"), EventTypeText.Label(r.EventType ?? string.Empty))
                : string.Format(System.Globalization.CultureInfo.InvariantCulture, Localizer.T("Rules.IoActionDo"),
                    portById.TryGetValue(r.OutputPortId ?? 0, out var o) ? DescribePort(o) : $"#{r.OutputPortId}");

            // 清單要能一眼看到整條鏈：動作之外還有連動（帶畫面／截圖／地圖／播音）與復歸秒數。
            var links = new List<string>();
            if (r.LinkChannelId is not null)
            {
                links.Add(Localizer.T("Rules.IoLinkCamera"));
                if (r.LinkFullscreen)
                {
                    links.Add(Localizer.T("Rules.IoFullscreen"));
                }
            }

            if (r.LinkSnapshot)
            {
                links.Add(Localizer.T("Rules.IoLinkSnapshot"));
            }

            if (r.LinkMap)
            {
                links.Add(Localizer.T("Rules.IoLinkMap"));
            }

            if (!string.IsNullOrWhiteSpace(r.LinkSoundPath))
            {
                links.Add(Localizer.T("Rules.IoLinkSound"));
            }

            if (r.OutputSeconds > 0)
            {
                links.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture, Localizer.T("Rules.IoLinkOutput"), r.OutputSeconds));
            }

            if (r.ResetSeconds > 0)
            {
                links.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture, Localizer.T("Rules.IoLinkReset"), r.ResetSeconds));
            }

            if (links.Count > 0)
            {
                action += "；" + string.Join("、", links);
            }

            return new IoRuleRowViewModel
            {
                Rule = r,
                InputText = input,
                ActionText = action,
            };
        }).ToList();
        IoRuleList.ItemsSource = rows;
    }

    private void OnIoRuleAddToggleClicked(object sender, RoutedEventArgs e)
    {
        if (IoRulesEditPanel.Visibility != Visibility.Visible)
        {
            _editingIoRuleId = null;
        }

        IoRulesEditPanel.Visibility = IoRulesEditPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void OnIoRuleRefreshClicked(object sender, RoutedEventArgs e)
    {
        ReloadIoRuleChoices();
        RefreshIoRules();
    }

    private void OnIoRuleActionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (IoRuleOutputCombo is null || IoRuleEventTypeBox is null)
        {
            return;
        }

        var isDo = ReferenceEquals(IoRuleActionCombo.SelectedItem, IoRuleActionDoItem);
        IoRuleOutputCombo.Visibility = isDo ? Visibility.Visible : Visibility.Collapsed;
        IoRuleEventTypeBox.Visibility = isDo ? Visibility.Collapsed : Visibility.Visible;
    }

    private static long? SelectedPortId(System.Windows.Controls.ComboBox combo)
        => (combo.SelectedItem as ComboBoxItem)?.Tag as long?;

    private static string? NullIfEmpty(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static int ParseSeconds(string text) =>
        int.TryParse(text.Trim(), out var value) && value > 0 ? value : 0;

    /// <summary>挑選對講／警報音檔（觸發時主機播放）。</summary>
    private void OnIoRuleSoundBrowseClicked(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Localizer.T("Talk.PickTitle"),
            Filter = Localizer.T("Talk.FileFilter"),
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) == true)
        {
            IoRuleSoundBox.Text = dialog.FileName;
        }
    }

    /// <summary>點「編輯」：把這條 IO 連動的值載回表單並切到編輯模式。</summary>
    private void OnIoRuleEditClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { DataContext: IoRuleRowViewModel row })
        {
            return;
        }

        var rule = row.Rule;
        _editingIoRuleId = rule.Id;

        SelectComboByTag(IoRuleInputCombo, rule.InputPortId);
        var isDo = rule.ActionKind == IoActionKind.ToggleDo;
        IoRuleActionCombo.SelectedItem = isDo ? IoRuleActionDoItem : IoRuleActionAlarmItem;
        if (isDo)
        {
            SelectComboByTag(IoRuleOutputCombo, rule.OutputPortId);
        }
        else
        {
            IoRuleEventTypeBox.Text = rule.EventType ?? string.Empty;
        }

        var culture = System.Globalization.CultureInfo.InvariantCulture;
        IoRuleRetriggerBox.Text = rule.RetriggerSec.ToString(culture);
        IoRuleEnabledBox.IsChecked = rule.Enabled;
        SelectComboByTag(IoRuleLinkCombo, rule.LinkChannelId);
        IoRuleFullscreenBox.IsChecked = rule.LinkFullscreen;
        IoRuleSnapshotBox.IsChecked = rule.LinkSnapshot;
        IoRuleMapBox.IsChecked = rule.LinkMap;
        IoRuleSoundBox.Text = rule.LinkSoundPath ?? string.Empty;
        IoRuleOutputSecBox.Text = rule.OutputSeconds.ToString(culture);
        IoRuleResetBox.Text = rule.ResetSeconds.ToString(culture);

        IoRulesEditPanel.Visibility = Visibility.Visible;
    }

    private void OnIoRuleConfirmed(object sender, RoutedEventArgs e)
    {
        try
        {
            var input = SelectedPortId(IoRuleInputCombo);
            if (input is null)
            {
                RulesStatusText.Text = Localizer.T("Rules.IoNeedInput");
                return;
            }

            var isDo = ReferenceEquals(IoRuleActionCombo.SelectedItem, IoRuleActionDoItem);
            var output = isDo ? SelectedPortId(IoRuleOutputCombo) : null;
            if (isDo && output is null)
            {
                RulesStatusText.Text = Localizer.T("Rules.IoNeedTarget");
                return;
            }

            var eventType = isDo ? null : (IoRuleEventTypeBox.Text ?? string.Empty).Trim();
            if (!isDo && string.IsNullOrWhiteSpace(eventType))
            {
                RulesStatusText.Text = Localizer.T("Rules.IoNeedEventType");
                return;
            }

            if (!int.TryParse(IoRuleRetriggerBox.Text.Trim(), out var retrigger) || retrigger < 0)
            {
                RulesStatusText.Text = Localizer.T("Rules.IoNeedTarget");
                return;
            }

            var enabled = IoRuleEnabledBox.IsChecked == true;
            var linkChannel = (IoRuleLinkCombo.SelectedItem as ComboBoxItem)?.Tag as int?;
            var wasEdit = _editingIoRuleId is not null;
            long ruleId;
            if (_editingIoRuleId is long editingIoRuleId)
            {
                _ioRules.Update(
                    editingIoRuleId,
                    input.Value,
                    isDo ? IoActionKind.ToggleDo : IoActionKind.Alarm,
                    output,
                    eventType,
                    retrigger,
                    enabled,
                    linkChannel,
                    IoRuleFullscreenBox.IsChecked == true,
                    IoRuleSnapshotBox.IsChecked == true,
                    NullIfEmpty(IoRuleSoundBox.Text),
                    IoRuleMapBox.IsChecked == true,
                    ParseSeconds(IoRuleResetBox.Text),
                    ParseSeconds(IoRuleOutputSecBox.Text));
                ruleId = editingIoRuleId;
                _editingIoRuleId = null;
            }
            else
            {
                ruleId = _ioRules.Add(
                    input.Value,
                    isDo ? IoActionKind.ToggleDo : IoActionKind.Alarm,
                    output,
                    eventType,
                    retrigger,
                    enabled,
                    linkChannel,
                    IoRuleFullscreenBox.IsChecked == true,
                    IoRuleSnapshotBox.IsChecked == true,
                    NullIfEmpty(IoRuleSoundBox.Text),
                    IoRuleMapBox.IsChecked == true,
                    ParseSeconds(IoRuleResetBox.Text),
                    ParseSeconds(IoRuleOutputSecBox.Text));
            }
            IoRulesEditPanel.Visibility = Visibility.Collapsed;
            RefreshIoRules();
            RulesStatusText.Text = string.Format(System.Globalization.CultureInfo.InvariantCulture, Localizer.T(wasEdit ? "Rules.IoUpdated" : "Rules.IoAdded"), ruleId);
            _ioRulesChanged?.Invoke();
        }
        catch (Exception ex)
        {
            RulesStatusText.Text = string.Format(System.Globalization.CultureInfo.InvariantCulture, Localizer.T("Rules.IoFailed"), ex.Message);
        }
    }

    private void OnIoRuleToggleClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { DataContext: IoRuleRowViewModel row })
        {
            return;
        }

        _ioRules.SetEnabled(row.Rule.Id, !row.Rule.Enabled);
        RefreshIoRules();
        _ioRulesChanged?.Invoke();
    }

    private void OnIoRuleDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { DataContext: IoRuleRowViewModel row })
        {
            return;
        }

        _ioRules.Delete(row.Rule.Id);
        RefreshIoRules();
        _ioRulesChanged?.Invoke();
    }

    // ── 排程任務（scheduled_tasks）：重開機／定時截圖／重連攝影機。
    // 到點判定在 Shared.MaintenanceTaskPlanner（純函式）；執行在 App.Services.MaintenanceTaskHost。
    // 這裡只負責編輯與存取。建立當下就寫入 last_run（宿主以「上次執行」為基準），
    // 所以新建任務的第一次執行一定落在下一個到點時刻，
    // 不會有「15:00 建一顆每天 03:00 重開機，存好就立刻重開」這種事故。

    private sealed class TaskRowViewModel
    {
        public required ScheduledTaskRecord Task { get; init; }

        public string NameText => Task.Name;

        public string KindText => Task.Kind switch
        {
            MaintenanceTaskKind.Reboot => Localizer.T("Tasks.KindReboot"),
            MaintenanceTaskKind.Snapshot => Localizer.T("Tasks.KindSnapshot"),
            MaintenanceTaskKind.RestartApp => Localizer.T("Tasks.KindRestartApp"),
            _ => Localizer.T("Tasks.KindReconnect"),
        };

        public string ScheduleText => DescribeSchedule(Task);

        public string LastRunText => Task.LastRunUtc is { } run
            ? string.Format(System.Globalization.CultureInfo.InvariantCulture, Localizer.T("Tasks.LastRunText"), run.ToLocalTime(), Task.LastResult ?? string.Empty)
            : Localizer.T("Tasks.LastNever");

        public string EnabledText => Task.Enabled ? Localizer.T("Tasks.Enabled") : Localizer.T("Tasks.Disabled");

        public string EnabledColor => Task.Enabled ? "#8AE08A" : "#E0B0B0";

        public string ToggleText => Task.Enabled ? Localizer.T("Tasks.Disable") : Localizer.T("Tasks.Enable");

        public string RunText => Localizer.T("Tasks.Run");

        public string EditText => Localizer.T("Tasks.Edit");

        public string DeleteText => Localizer.T("Tasks.Delete");
    }

    private static string DescribeSchedule(ScheduledTaskRecord task)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        return task.ScheduleKind switch
        {
            MaintenanceScheduleKind.Daily => string.Format(culture, Localizer.T("Tasks.SchedDailyText"), task.TimeOfDay / 100, task.TimeOfDay % 100),
            MaintenanceScheduleKind.Weekly => string.Format(culture, Localizer.T("Tasks.SchedWeeklyText"), DescribeWeekdays(task.WeekdaysMask), task.TimeOfDay / 100, task.TimeOfDay % 100),
            _ => string.Format(culture, Localizer.T("Tasks.SchedIntervalText"), task.IntervalMinutes),
        };
    }

    private static string DescribeWeekdays(int mask)
    {
        var names = new[] { "Dow0", "Dow1", "Dow2", "Dow3", "Dow4", "Dow5", "Dow6" };
        var selected = new System.Collections.Generic.List<string>();
        for (var day = 0; day < 7; day++)
        {
            if ((mask & (1 << day)) != 0)
            {
                selected.Add(Localizer.T("Tasks." + names[day]));
            }
        }

        return string.Join("/", selected);
    }

    private void ReloadTaskChannels()
    {
        TaskChannelCombo.Items.Clear();
        TaskChannelCombo.Items.Add(new ComboBoxItem
        {
            Content = Localizer.T("Tasks.AllChannels"),
            Tag = null,
        });
        foreach (var channel in _channels.List())
        {
            TaskChannelCombo.Items.Add(new ComboBoxItem
            {
                Content = $"#{channel.Id} ({channel.Name})",
                Tag = channel.Id,
            });
        }

        TaskChannelCombo.SelectedIndex = 0;
    }

    private void RefreshTasks()
    {
        TaskList.ItemsSource = _taskRepo.List().Select(t => new TaskRowViewModel { Task = t }).ToList();
    }

    private void OnTaskAddToggleClicked(object sender, RoutedEventArgs e)
    {
        if (TasksEditPanel.Visibility != Visibility.Visible)
        {
            _editingTaskId = null;
        }

        TasksEditPanel.Visibility = TasksEditPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void OnTaskRefreshClicked(object sender, RoutedEventArgs e)
    {
        ReloadTaskChannels();
        RefreshTasks();
    }

    private void OnTaskSchedChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (TaskTimeBox is null || TaskIntervalBox is null || TaskWeekdaysPanel is null || TaskTimeLabel is null)
        {
            return;
        }

        var isInterval = ReferenceEquals(TaskSchedCombo.SelectedItem, TaskSchedIntervalItem);
        var isWeekly = ReferenceEquals(TaskSchedCombo.SelectedItem, TaskSchedWeeklyItem);
        TaskTimeBox.Visibility = isInterval ? Visibility.Collapsed : Visibility.Visible;
        TaskTimeLabel.Visibility = TaskTimeBox.Visibility;
        TaskTimeLabel.Margin = TaskTimeBox.Visibility == Visibility.Visible
            ? new Thickness(16, 0, 0, 0)
            : new Thickness(0);
        TaskIntervalBox.Visibility = isInterval ? Visibility.Visible : Visibility.Collapsed;
        TaskIntervalLabel.Visibility = TaskIntervalBox.Visibility;
        TaskIntervalUnit.Visibility = TaskIntervalBox.Visibility;
        TaskWeekdaysPanel.Visibility = isWeekly ? Visibility.Visible : Visibility.Collapsed;
    }

    private static int? ParseHhmm(string? text)
    {
        text = (text ?? string.Empty).Trim();
        if (text.Length is < 3 or > 4 || !int.TryParse(text, out var parsed))
        {
            return null;
        }

        return parsed / 100 > 23 || parsed % 100 > 59 ? null : parsed;
    }

    /// <summary>點「編輯」：把這顆排程任務的值載回表單並切到編輯模式。</summary>
    private void OnTaskEditClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { DataContext: TaskRowViewModel row })
        {
            return;
        }

        var task = row.Task;
        _editingTaskId = task.Id;
        TaskNameBox.Text = task.Name;
        TaskKindCombo.SelectedItem = task.Kind switch
        {
            MaintenanceTaskKind.Reboot => TaskKindRebootItem,
            MaintenanceTaskKind.Snapshot => TaskKindSnapshotItem,
            MaintenanceTaskKind.ReconnectChannels => TaskKindReconnectItem,
            MaintenanceTaskKind.RestartApp => TaskKindRestartAppItem,
            // 捨棄臂不可省：未命名枚舉值（CS8524）在 TreatWarningsAsErrors 下是錯誤；
            // 未來新增種類時這裡會被窮舉檢查提醒補上對應的下拉項目。
            _ => TaskKindReconnectItem,
        };
        TaskSchedCombo.SelectedItem = task.ScheduleKind switch
        {
            MaintenanceScheduleKind.Daily => TaskSchedDailyItem,
            MaintenanceScheduleKind.Weekly => TaskSchedWeeklyItem,
            _ => TaskSchedIntervalItem,
        };

        var culture = System.Globalization.CultureInfo.InvariantCulture;
        TaskTimeBox.Text = task.TimeOfDay.ToString("0000", culture);
        TaskIntervalBox.Text = task.IntervalMinutes.ToString(culture);
        var boxes = new[] { TaskDow0, TaskDow1, TaskDow2, TaskDow3, TaskDow4, TaskDow5, TaskDow6 };
        for (var day = 0; day < boxes.Length; day++)
        {
            boxes[day].IsChecked = MaintenanceWeekdays.Has(task.WeekdaysMask, (DayOfWeek)day);
        }

        SelectComboByTag(TaskChannelCombo, task.ChannelId);
        TaskEnabledBox.IsChecked = task.Enabled;

        TasksEditPanel.Visibility = Visibility.Visible;
    }

    private void OnTaskConfirmed(object sender, RoutedEventArgs e)
    {
        try
        {
            var name = (TaskNameBox.Text ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                RulesStatusText.Text = Localizer.T("Tasks.NeedName");
                return;
            }

            var kind = ReferenceEquals(TaskKindCombo.SelectedItem, TaskKindSnapshotItem) ? MaintenanceTaskKind.Snapshot
                : ReferenceEquals(TaskKindCombo.SelectedItem, TaskKindReconnectItem) ? MaintenanceTaskKind.ReconnectChannels
                : ReferenceEquals(TaskKindCombo.SelectedItem, TaskKindRestartAppItem) ? MaintenanceTaskKind.RestartApp
                : MaintenanceTaskKind.Reboot;

            var isInterval = ReferenceEquals(TaskSchedCombo.SelectedItem, TaskSchedIntervalItem);
            var isWeekly = ReferenceEquals(TaskSchedCombo.SelectedItem, TaskSchedWeeklyItem);

            if (kind == MaintenanceTaskKind.Reboot && isInterval)
            {
                RulesStatusText.Text = Localizer.T("Tasks.RebootIntervalDenied");
                return;
            }

            var timeOfDay = 0;
            if (!isInterval)
            {
                var parsed = ParseHhmm(TaskTimeBox.Text);
                if (parsed is null)
                {
                    RulesStatusText.Text = Localizer.T("Tasks.NeedTime");
                    return;
                }

                timeOfDay = parsed.Value;
            }

            var weekdays = MaintenanceWeekdays.All;
            if (isWeekly)
            {
                weekdays = 0;
                var boxes = new[] { TaskDow0, TaskDow1, TaskDow2, TaskDow3, TaskDow4, TaskDow5, TaskDow6 };
                for (var day = 0; day < boxes.Length; day++)
                {
                    if (boxes[day].IsChecked == true)
                    {
                        weekdays |= 1 << day;
                    }
                }

                if (weekdays == 0)
                {
                    RulesStatusText.Text = Localizer.T("Tasks.NeedWeekday");
                    return;
                }
            }

            var interval = 0;
            if (isInterval)
            {
                if (!int.TryParse((TaskIntervalBox.Text ?? string.Empty).Trim(), out interval) || interval is < 1 or > 10080)
                {
                    RulesStatusText.Text = Localizer.T("Tasks.NeedInterval");
                    return;
                }
            }

            var scheduleKind = isInterval ? MaintenanceScheduleKind.Interval
                : isWeekly ? MaintenanceScheduleKind.Weekly
                : MaintenanceScheduleKind.Daily;
            var channelId = (TaskChannelCombo.SelectedItem as ComboBoxItem)?.Tag as int?;
            var snapshotChannel = kind == MaintenanceTaskKind.Snapshot ? channelId : null;
            var taskEnabled = TaskEnabledBox.IsChecked == true;
            // 編輯不重置執行狀態（倉匨的 Update 刻意不動 last_run）：
            // 否則編一下「每天 03:00 重開機」等於把今天已跑抹掀，下一輪又到點重開一次。
            var wasEdit = _editingTaskId is not null;
            long taskId;
            if (_editingTaskId is long editingTaskId)
            {
                _taskRepo.Update(editingTaskId, name, kind, scheduleKind, timeOfDay, weekdays, interval, snapshotChannel, taskEnabled);
                taskId = editingTaskId;
                _editingTaskId = null;
            }
            else
            {
                taskId = _taskRepo.Add(name, kind, scheduleKind, timeOfDay, weekdays, interval, snapshotChannel, taskEnabled);
            }

            TasksEditPanel.Visibility = Visibility.Collapsed;
            RefreshTasks();
            RulesStatusText.Text = string.Format(System.Globalization.CultureInfo.InvariantCulture, Localizer.T(wasEdit ? "Tasks.Updated" : "Tasks.Added"), taskId);
        }
        catch (Exception ex)
        {
            RulesStatusText.Text = string.Format(System.Globalization.CultureInfo.InvariantCulture, Localizer.T("Tasks.Failed"), ex.Message);
        }
    }

    /// <summary>
    /// 手動立刻執行一次。重開機是會讓所有人離席的動作，必須先確認；
    /// 其餘動作（截圖／重連）無害，直接跑。結果寫回狀態列。
    /// </summary>
    private async void OnTaskRunClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { DataContext: TaskRowViewModel row })
        {
            return;
        }

        var run = _runTaskNow;
        if (run is null)
        {
            RulesStatusText.Text = Localizer.T("Tasks.RunUnavailable");
            return;
        }

        if (row.Task.Kind is MaintenanceTaskKind.Reboot or MaintenanceTaskKind.RestartApp)
        {
            var confirm = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                Localizer.T("Tasks.RunRebootConfirm"),
                row.Task.Name);
            if (MessageBox.Show(this, confirm, Localizer.T("Tasks.RunTitle"),
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            {
                return;
            }
        }

        try
        {
            var result = await run(row.Task.Id);
            RulesStatusText.Text = result is null
                ? Localizer.T("Tasks.RunUnavailable")
                : string.Format(System.Globalization.CultureInfo.InvariantCulture, Localizer.T("Tasks.RunDone"), result);
        }
        catch (Exception ex)
        {
            RulesStatusText.Text = string.Format(System.Globalization.CultureInfo.InvariantCulture, Localizer.T("Tasks.Failed"), ex.Message);
        }
    }

    private void OnTaskToggleClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { DataContext: TaskRowViewModel row })
        {
            return;
        }

        _taskRepo.SetEnabled(row.Task.Id, !row.Task.Enabled);
        RefreshTasks();
    }

    private void OnTaskDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { DataContext: TaskRowViewModel row })
        {
            return;
        }

        _taskRepo.Delete(row.Task.Id);
        RefreshTasks();
    }
}