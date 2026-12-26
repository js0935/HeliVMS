using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using HeliVMS.Alarms;
using HeliVMS.App.Services;
using HeliVMS.Devices.Onvif;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.App;

/// <summary>
/// 感測器 IO 測試視窗（M75，§14.1 #16）：列出 DI/DO 埠與動作鏈規則；「切換閉合＋餵入狀態」呼叫
/// <see cref="IoRuleEngine"/> 模擬接點變化，狀態列回報觸發事件。實體採樣（GPIO/模組）留真機層。
/// <para>
/// 餵入改走 <see cref="IoRuleHost"/>（M74 落地層）：觸發的警報動作會真的寫入 alarm_events，
/// DO 動作經 <see cref="OnvifIoOutputWriter"/> 打到頻道所綁攝影機的 ONVIF 繼電器
/// ——先前用預設的空寫入器，規則看起來有反應、現場的閘門／警燈卻不會動。
/// </para>
/// <para>
/// ONVIF 的繼電器是接上去才問得到的（權杖不透明），所以寫入器在每次動作時才列舉；
/// 攝影機連不上或找不到對應繼電器只記在狀態列與稽核，不讓規則鏈中斷。
/// </para>
/// </summary>
public partial class IoWindow : Window
{
    private readonly IoPortRepository _ports;
    private readonly IoRuleRepository _rules;
    private readonly IoRuleHost _host;
    private readonly IIoOutputWriter _outputWriter;
    private readonly Dictionary<long, bool> _physical = new();
    private readonly ObservableCollection<PortRow> _portRows = new();
    private readonly ObservableCollection<RuleRow> _ruleRows = new();
    private int _triggerCount;

    public IoWindow(
        SqliteStore store,
        IIoOutputWriter? modbusWriter = null,
        IoSopRepository? sops = null,
        NotificationService? notifications = null,
        Func<AlarmEventRecord, Task>? routeAlarm = null,
        IoRuleHostActionHandler? hostAction = null,
        Func<int>? acknowledgeAlarms = null,
        Action<string>? log = null)
    {
        _ports = new IoPortRepository(store);
        _rules = new IoRuleRepository(store);
        var audit = new AuditLogRepository(store);
        var onvif = new OnvifIoOutputWriter(
            _ports,
            new ChannelRepository(store),
            new DeviceRepository(store, audit),
            ListRelaysAsync,
            SwitchRelayAsync,
            audit);
        // 輸出失敗（攝影機端）顯示在狀態列；路由後的 Modbus 失敗走 ModbusIoOutputWriter 的回呼。
        onvif.Failed += (_, reason) => Dispatcher.BeginInvoke(
            new Action(() => IoStatusText.Text = string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Io.OutputFailed"), reason)));
        _outputWriter = modbusWriter is null
            ? onvif
            : new RoutingIoOutputWriter(_ports, onvif, modbusWriter);
        _host = new IoRuleHost(_ports, _rules, new AlarmEventRepository(store), _outputWriter);
        _host.ConfigureIntegrations(sops, notifications, routeAlarm, hostAction, log, acknowledgeAlarms);
        InitializeComponent();
        ApplyI18n();

        IoPortList.ItemsSource = _portRows;
        IoRuleList.ItemsSource = _ruleRows;

        foreach (var di in _ports.List().Where(p => p.Kind == IoPortKind.Di))
        {
            IoDiCombo.Items.Add(string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Io.DiComboItem"), di.Number, di.Name));
            _physical[di.Id] = false;
        }

        if (IoDiCombo.Items.Count > 0)
        {
            IoDiCombo.SelectedIndex = 0;
        }

        RefreshViews();
    }

    /// <summary>依現況語言套用標題、標籤、按鈕與兩份清單的欄位文字。</summary>
    private void ApplyI18n()
    {
        Title = Localizer.T("Io.Title");
        IoHeadingText.Text = Localizer.T("Io.Heading");
        IoDiLabel.Text = Localizer.T("Io.DiPort");
        IoClosedCheck.Content = Localizer.T("Io.Closed");
        IoFireButton.Content = Localizer.T("Io.Fire");
        IoFireButton.ToolTip = Localizer.T("Io.FireTip");

        if (IoPortList.View is GridView portGrid && portGrid.Columns.Count >= 5)
        {
            portGrid.Columns[0].Header = Localizer.T("Io.ColKind");
            portGrid.Columns[2].Header = Localizer.T("Io.ColName");
            portGrid.Columns[3].Header = Localizer.T("Io.ColPolarity");
            portGrid.Columns[4].Header = Localizer.T("Io.ColState");
        }

        if (IoRuleList.View is GridView ruleGrid && ruleGrid.Columns.Count >= 5)
        {
            ruleGrid.Columns[0].Header = Localizer.T("Io.ColRule");
            ruleGrid.Columns[1].Header = Localizer.T("Io.ColInputPort");
            ruleGrid.Columns[2].Header = Localizer.T("Io.ColAction");
            ruleGrid.Columns[3].Header = Localizer.T("Io.ColRetrigger");
            ruleGrid.Columns[4].Header = Localizer.T("Io.ColEnabled");
        }
    }

    private sealed record PortRow(long Id, string KindText, int Number, string Name, string PolarityText, string StateText);

    private sealed record RuleRow(long Id, string InputText, string ActionText, int RetriggerSec, string EnabledText);

    private void RefreshViews()
    {
        _portRows.Clear();
        foreach (var p in _ports.List())
        {
            var value = p.Kind switch
            {
                IoPortKind.Di => _host.GetInputState(p.Id),
                _ => _host.GetOutputState(p.Id),
            };
            _portRows.Add(new PortRow(
                p.Id,
                p.Kind == IoPortKind.Di ? "DI" : "DO",
                p.Number,
                p.Name,
                p.Polarity == IoPolarity.NormallyClosed ? Localizer.T("Io.NormallyClosed") : Localizer.T("Io.NormallyOpen"),
                value is null ? Localizer.T("Io.Unknown") : (value.Value ? Localizer.T("Io.Open") : Localizer.T("Io.Close"))));
        }

        _ruleRows.Clear();
        foreach (var r in _rules.List())
        {
            var input = _ports.Get(r.InputPortId);
            var actionText = r.ActionKind switch
            {
                IoActionKind.Alarm => string.Format(CultureInfo.InvariantCulture, Localizer.T("Io.ActionAlarm"), r.EventType),
                IoActionKind.ToggleDo => string.Format(CultureInfo.InvariantCulture, Localizer.T("Io.ActionSwitchDo"), _ports.Get(r.OutputPortId ?? 0)?.Number ?? 0),
                IoActionKind.RouteAlarm => string.Format(CultureInfo.InvariantCulture, Localizer.T("Io.ActionRouteAlarm"), r.EventType),
                IoActionKind.BringToWall => Localizer.T("Io.ActionBringToWall"),
                IoActionKind.Snapshot => Localizer.T("Io.ActionSnapshot"),
                IoActionKind.Sound => Localizer.T("Io.ActionSound"),
                IoActionKind.MapFocus => Localizer.T("Io.ActionMapFocus"),
                IoActionKind.ResetLayout => string.Format(CultureInfo.InvariantCulture, Localizer.T("Io.ActionResetLayout"), r.ResetSeconds),
                IoActionKind.PtzPreset => Localizer.T("Io.ActionPtzPreset"),
                IoActionKind.Notify => Localizer.T("Io.ActionNotify"),
                IoActionKind.Sop => Localizer.T("Io.ActionSop"),
                IoActionKind.AcknowledgeAlarms => Localizer.T("Io.ActionAcknowledgeAlarms"),
                IoActionKind.AccessEmergency => Localizer.T("Io.ActionAccessEmergency"),
                _ => string.Format(CultureInfo.InvariantCulture, Localizer.T("Io.ActionSwitchDo"), _ports.Get(r.OutputPortId ?? 0)?.Number ?? 0),
            };
            _ruleRows.Add(new RuleRow(
                r.Id,
                input is null ? $"#{r.InputPortId}" : $"DI#{input.Number}",
                actionText,
                r.RetriggerSec,
                r.Enabled ? Localizer.T("Io.Enabled") : Localizer.T("Io.Disabled")));
        }
    }

    private async void OnFireClicked(object sender, RoutedEventArgs e)
    {
        var di = SelectedDi();
        if (di is null)
        {
            IoStatusText.Text = Localizer.T("Io.SelectDi");
            return;
        }

        var closed = IoClosedCheck.IsChecked == true;
        _physical[di.Id] = closed;
        IoPhysicalLabel.Text = string.Format(
            CultureInfo.InvariantCulture, Localizer.T("Io.Physical"),
            _physical[di.Id] ? Localizer.T("Io.ClosedState") : Localizer.T("Io.OpenState"));
        var actions = await _host.FeedAsync(di.Id, closed);
        if (actions.Count == 0)
        {
            IoStatusText.Text = string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Io.NoTrigger"), di.Number,
                _host.GetInputState(di.Id) == true ? Localizer.T("Io.Open") : Localizer.T("Io.Close"));
        }
        else
        {
            _triggerCount++;
            var summary = string.Join(Localizer.T("Io.Separator"), actions.Select(SummaryOfAction));
            IoStatusText.Text = string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Io.Triggered"), _triggerCount, summary);
        }

        RefreshViews();
    }

    /// <summary>動作摘要（狀態列顯示用；涵蓋 §17 全部動作種類）。</summary>
    private string SummaryOfAction(IoAction action) => action.Kind switch
    {
        IoActionKind.Alarm => string.Format(CultureInfo.InvariantCulture, Localizer.T("Io.SummaryAlarm"), action.EventType),
        IoActionKind.ToggleDo => string.Format(CultureInfo.InvariantCulture, Localizer.T("Io.SummaryDo"),
            _host.GetOutputState(action.OutputPortId ?? 0) == true ? Localizer.T("Io.Open") : Localizer.T("Io.Close")),
        IoActionKind.RouteAlarm => string.Format(CultureInfo.InvariantCulture, Localizer.T("Io.SummaryRouteAlarm"), action.EventType),
        IoActionKind.BringToWall => Localizer.T("Io.SummaryBringToWall"),
        IoActionKind.Snapshot => Localizer.T("Io.SummarySnapshot"),
        IoActionKind.Sound => Localizer.T("Io.SummarySound"),
        IoActionKind.MapFocus => Localizer.T("Io.SummaryMapFocus"),
        IoActionKind.ResetLayout => string.Format(CultureInfo.InvariantCulture, Localizer.T("Io.SummaryResetLayout"), action.ResetSeconds),
        IoActionKind.PtzPreset => Localizer.T("Io.SummaryPtzPreset"),
        IoActionKind.Notify => Localizer.T("Io.SummaryNotify"),
        IoActionKind.Sop => Localizer.T("Io.SummarySop"),
        IoActionKind.AcknowledgeAlarms => Localizer.T("Io.SummaryAcknowledgeAlarms"),
        IoActionKind.AccessEmergency => Localizer.T("Io.SummaryAccessEmergency"),
        _ => action.Kind.ToString(),
    };

    /// <summary>列出設備繼電器（權杖與名稱）；ONVIF 服務的建立與 Web API 同一條路徑。</summary>
    private static async Task<IReadOnlyList<OnvifRelayRef>> ListRelaysAsync(
        DeviceRecord device, CancellationToken cancellationToken)
    {
        using var service = CreateOnvifService(device);
        var relays = await service.GetRelayOutputsAsync(cancellationToken).ConfigureAwait(false);
        return relays.Select(r => new OnvifRelayRef(r.Token, r.Name)).ToList();
    }

    private static async Task SwitchRelayAsync(
        DeviceRecord device, string relayToken, bool active, CancellationToken cancellationToken)
    {
        using var service = CreateOnvifService(device);
        await service.SetRelayOutputStateAsync(relayToken, active, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 以設備資料建立 ONVIF 服務；位址與憑證解析集中在
    /// <see cref="OnvifServiceFactory"/>（設定中心、DI 監視器與這裡共用一份，
    /// 少一處忘了 SafeUnprotect 就會變成「只有這個功能連不上」）。
    /// </summary>
    private static OnvifDeviceService CreateOnvifService(DeviceRecord device)
        => OnvifServiceFactory.Create(device);

    private IoPortRecord? SelectedDi()
    {
        var idx = IoDiCombo.SelectedIndex;
        if (idx < 0)
        {
            return null;
        }

        var diList = _ports.List().Where(p => p.Kind == IoPortKind.Di).ToList();
        return idx < diList.Count ? diList[idx] : null;
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e) => Close();

    private void OnWindowKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            Close();
        }
    }
}