namespace HeliVMS.Storage;

/// <summary>
/// 引擎產出之一個 IO 動作（M74；§17 擴充為多動作／延遲／SOP）：由規則觸發，App/落地層負責執行
/// （alarm_events / DO 實際輸出 / 帶畫面、截圖、播音、地圖、PTZ、通知等警報動作）。
/// </summary>
/// <remarks>
/// 尾端欄位是 §17 新增的 optional 參數（<see cref="DelayMs"/>、<see cref="Param"/>、
/// <see cref="SopGroupId"/>、<see cref="ActionSeq"/>、<see cref="OutputOn"/>），保持舊位置參數相容。
/// <see cref="OutputOn"/> 是引擎在這次 ToggleDo 反相後的邏輯狀態（多個 DO 各自獨立）。
/// </remarks>
public sealed record IoAction(
    IoActionKind Kind,
    long RuleId,
    long ChannelId,
    long InputPortId,
    long? OutputPortId,
    string? EventType,
    int? LinkChannelId = null,
    bool LinkFullscreen = false,
    bool LinkSnapshot = false,
    string? LinkSoundPath = null,
    bool LinkMap = false,
    int ResetSeconds = 0,
    int OutputSeconds = 0,
    int DelayMs = 0,
    string? Param = null,
    long? SopGroupId = null,
    int ActionSeq = 0,
    bool OutputOn = false);

/// <summary>
/// 感測器動作鏈引擎（M74，§14.1 #16；§17 多動作與觸發語意，純 BCL）：以「邏輯值」運算——
/// 實體值經極性轉邏輯。
/// <para>
/// 觸發語意由規則的 <see cref="IoRuleRecord.TriggerMode"/> 決定：<c>edge</c> 僅在邏輯上昇沿
/// （false→true）觸發；<c>level</c>（Follow）在邏輯值為真期間每次饋入皆視為可觸發，受
/// <c>retrigger_sec</c> 冷卻節流。冷卻對所有動作種類一致（即使該規則沒有輸出埠也更新時間戳）。
/// </para>
/// <para>
/// 每條規則可帶有序多動作（<see cref="IoRuleRecord.Actions"/>，依 <c>Seq</c> 排序）；舊資料列沒有
/// 子列時由舊欄位合成一筆 legacy 動作。DO 輸出狀態由引擎持有（每個 ToggleDo 各自反相），
/// 以 GetOutputState 讀取。
/// </para>
/// </summary>
public sealed class IoRuleEngine
{
    private readonly IReadOnlyDictionary<long, IReadOnlyList<IoRuleRecord>> _rulesByInput;
    private readonly IReadOnlyDictionary<long, IoPortRecord> _ports;

    private readonly Dictionary<long, bool> _inputState = new();
    private readonly Dictionary<long, bool> _outputState = new();
    private readonly Dictionary<long, DateTime> _lastTrigger = new();

    public IoRuleEngine(IReadOnlyCollection<IoPortRecord> ports, IReadOnlyCollection<IoRuleRecord> rules)
    {
        _ports = ports.ToDictionary(p => p.Id);
        _rulesByInput = rules
            .GroupBy(r => r.InputPortId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<IoRuleRecord>)g.OrderBy(r => r.Id).ToList());
    }

    /// <summary>目前邏輯輸入狀態；尚未收過該埠任何訊號→null。</summary>
    public bool? GetInputState(long portId) => _inputState.TryGetValue(portId, out var v) ? v : null;

    /// <summary>目前邏輯輸出狀態；尚未被任何規則切換過→null。</summary>
    public bool? GetOutputState(long portId) => _outputState.TryGetValue(portId, out var v) ? v : null;

    /// <summary>反相一個輸出埠的邏輯狀態並回傳新值（SOP 展開的 ToggleDo 步驟與規則 ToggleDo 共用同一份狀態）。</summary>
    public bool ToggleOutput(long outputPortId)
    {
        var next = !(_outputState.TryGetValue(outputPortId, out var o) && o);
        _outputState[outputPortId] = next;
        return next;
    }

    /// <summary>清空所有狀態（等同新引擎）。</summary>
    public void Reset()
    {
        _inputState.Clear();
        _outputState.Clear();
        _lastTrigger.Clear();
    }

    /// <summary>
    /// 餵入一個實體輸入變化；回傳本次所產出之動作（依規則 Id 與動作 Seq 排序）。
    /// <paramref name="physicalOn"/>＝實體接點閉合與否；極性於引擎內轉換邏輯值。
    /// </summary>
    public IReadOnlyList<IoAction> OnInput(long portId, bool physicalOn, DateTime utcNow)
    {
        if (!_ports.TryGetValue(portId, out var port))
        {
            throw new ArgumentOutOfRangeException(nameof(portId), "未知埠。");
        }

        var logical = ToLogical(physicalOn, port.Polarity);
        var previous = _inputState.TryGetValue(portId, out var p) ? p : (bool?)null;
        _inputState[portId] = logical;

        if (!_rulesByInput.TryGetValue(portId, out var rules))
        {
            return Array.Empty<IoAction>();
        }

        var actions = new List<IoAction>();
        foreach (var rule in rules)
        {
            if (!rule.Enabled)
            {
                continue;
            }

            // 上升沿看的是「上一次邏輯值不是 true」；持續模式（Follow）只看現在是否為真。
            var triggered = rule.TriggerMode == IoTriggerMode.Level
                ? logical
                : previous != true && logical;
            if (!triggered)
            {
                continue;
            }

            var last = _lastTrigger.TryGetValue(rule.Id, out var t) ? t : (DateTime?)null;
            if (last is not null && (utcNow - last.Value).TotalSeconds < rule.RetriggerSec)
            {
                continue;
            }

            // 冷卻時間對所有動作種類一致更新：即使這條規則沒有可供反相的輸出埠，
            // 下一次饋入也必須被同一個冷卻窗節流。
            _lastTrigger[rule.Id] = utcNow;

            foreach (var record in ActionsOf(rule))
            {
                if (record.ActionKind == IoActionKind.ToggleDo)
                {
                    if (record.OutputPortId is not { } outputId)
                    {
                        continue;
                    }

                    var next = ToggleOutput(outputId);
                    actions.Add(ToAction(rule, port, portId, record, outputId, next));
                }
                else
                {
                    actions.Add(ToAction(rule, port, portId, record, null, false));
                }
            }
        }

        return actions;
    }

    private static IReadOnlyList<IoRuleActionRecord> ActionsOf(IoRuleRecord rule)
    {
        if (rule.Actions is { Count: > 0 } actions)
        {
            return actions.OrderBy(a => a.Seq).ToList();
        }

        return
        [
            new IoRuleActionRecord(
                0,
                rule.Id,
                0,
                rule.ActionKind,
                rule.OutputPortId,
                rule.EventType,
                rule.LinkChannelId,
                rule.LinkFullscreen,
                rule.LinkSnapshot,
                rule.LinkMap,
                rule.LinkSoundPath,
                rule.ResetSeconds,
                rule.OutputSeconds),
        ];
    }

    private static IoAction ToAction(
        IoRuleRecord rule,
        IoPortRecord port,
        long inputPortId,
        IoRuleActionRecord record,
        long? outputPortId,
        bool outputOn) => new(
            record.ActionKind,
            rule.Id,
            port.ChannelId,
            inputPortId,
            outputPortId,
            record.EventType,
            record.TargetChannelId,
            record.LinkFullscreen,
            record.LinkSnapshot,
            record.SoundPath,
            record.LinkMap,
            record.ResetSeconds,
            record.OutputSeconds,
            record.DelayMs,
            record.Param,
            record.SopGroupId,
            record.Seq,
            outputOn);

    private static bool ToLogical(bool physicalOn, IoPolarity polarity)
        => polarity == IoPolarity.NormallyClosed ? !physicalOn : physicalOn;
}
