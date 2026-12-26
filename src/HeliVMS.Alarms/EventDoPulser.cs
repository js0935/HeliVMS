namespace HeliVMS.Alarms;

/// <summary>
/// 事件規則驅動 DO：事件命中時把指定輸出埠設 ON，N 秒後自動 OFF。
/// </summary>
/// <remarks>
/// 同一個埠再次觸發時先取消舊計時，避免舊事件的 OFF 把新事件的 ON 關掉；
/// 單次寫入失敗只留 log，不影響事件規則其他動作（例如通知）。
/// </remarks>
public sealed class EventDoPulser
{
    private readonly Func<IIoOutputWriter> _writer;
    private readonly TimeProvider _clock;
    private readonly Action<string>? _log;
    private readonly Dictionary<long, CancellationTokenSource> _active = new();
    private readonly object _gate = new();
    private readonly Func<long, int?>? _pulseSecondsFor;

    public EventDoPulser(
        Func<IIoOutputWriter> writer,
        TimeProvider? clock = null,
        Action<string>? log = null,
        Func<long, int?>? pulseSecondsFor = null)
    {
        _writer = writer;
        _clock = clock ?? TimeProvider.System;
        _log = log;
        _pulseSecondsFor = pulseSecondsFor;
    }

    /// <summary>
    /// 跟隨模式：把埠設為 ON（事件持續期間保持）並取消該埠既有的脈衝計時。
    /// </summary>
    public void HoldOn(long portId) => SetHold(portId, true);

    /// <summary>跟隨模式：把埠設為 OFF 並取消該埠既有的脈衝計時。</summary>
    public void HoldOff(long portId) => SetHold(portId, false);

    /// <summary>
    /// 跟隨模式的定時版：ON，<paramref name="seconds"/> 秒後 OFF（§19 補：非運動事件的跟隨）。
    /// </summary>
    /// <remarks>
    /// 越線、遺留物、智慧警報這類事件沒有 <c>MotionEnded</c> 那種「結束」訊號，跟隨的結束點
    /// 取規則的自動復歸（ResetTime）秒數——本質上與脈衝相同，差別只在秒數來源是 ResetTime
    /// 而不是 DoSeconds。同一個埠再觸發時仍先取消前一次計時（沿用 <see cref="Trigger"/>）。
    /// </remarks>
    public void HoldFor(long portId, int seconds) => Trigger(portId, seconds);

    private void SetHold(long portId, bool on)
    {
        if (portId <= 0)
        {
            return;
        }

        lock (_gate)
        {
            if (_active.Remove(portId, out var previous))
            {
                previous.Cancel();
            }
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await _writer().WriteAsync(portId, on).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _log?.Invoke($"事件規則驅動 DO 埠 {portId} 失敗：{ex.Message}");
            }
        });
    }

    /// <summary>觸發一個 DO 脈衝：ON，<paramref name="seconds"/> 秒後 OFF。</summary>
    public void Trigger(long portId, int seconds)
    {
        if (portId <= 0)
        {
            return;
        }

        // 脈衝秒數（§147）：規則給的秒數優先；規則沒給（<= 0）而這個埠綁了門禁 → 用門的開門時間。
        var resolved = HeliVMS.Storage.AccessDoorPulseResolver.Resolve(
            seconds,
            seconds > 0 ? null : _pulseSecondsFor?.Invoke(portId));
        if (resolved <= 0)
        {
            return;
        }

        seconds = resolved;

        CancellationTokenSource cts;
        lock (_gate)
        {
            if (_active.Remove(portId, out var previous))
            {
                previous.Cancel();
            }

            cts = new CancellationTokenSource();
            _active[portId] = cts;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await _writer().WriteAsync(portId, true).ConfigureAwait(false);
                await Task.Delay(TimeSpan.FromSeconds(seconds), _clock, cts.Token).ConfigureAwait(false);
                await _writer().WriteAsync(portId, false).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // 新事件接手，舊脈衝的 OFF 不再執行。
            }
            catch (Exception ex)
            {
                _log?.Invoke($"事件規則驅動 DO 埠 {portId} 失敗：{ex.Message}");
            }
            finally
            {
                lock (_gate)
                {
                    if (_active.TryGetValue(portId, out var current) && ReferenceEquals(current, cts))
                    {
                        _active.Remove(portId);
                    }
                }

                cts.Dispose();
            }
        });
    }
}
