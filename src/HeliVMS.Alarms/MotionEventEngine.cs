using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>
/// 運動事件引擎（§5.3）：串接 <see cref="FrameDifferenceMotionDetector"/>，
/// 以「連續偵測合成單一事件」方式去重——運動中止（冷卻窗口）超過門檻才寫一筆
/// alarm_events（motion），並以首動幀儲存 BMP 快照。斷線重連／頻道切換呼叫 <see cref="Reset"/>。
/// </summary>
public sealed class MotionEventEngine : IDisposable
{
    private const long CooldownMs = 800;
    private const long MinEventMs = 400;

    private readonly int _channelId;
    private readonly AlarmEventRepository _repo;
    private readonly string _snapshotDir;
    private readonly FrameDifferenceMotionDetector _detector;
    private readonly Func<DateTime> _utcNow;
    private readonly object _gate = new();

    private bool _armed;
    private DateTime _armedUtc;
    private DateTime _lastMotionUtc;
    private byte[] _firstMotionPixels = [];
    private int _firstMotionWidth;
    private int _firstMotionHeight;
    private bool _snapshotReady;
    private double _peakRatio;

    public MotionEventEngine(int channelId, AlarmEventRepository repo, string snapshotDir, double sensitivity = 0.5,
        Func<DateTime>? utcNow = null, bool[]? motionMask = null)
    {
        _channelId = channelId;
        _repo = repo;
        _snapshotDir = snapshotDir;
        _detector = new FrameDifferenceMotionDetector(sensitivity, motionMask);
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    /// <summary>運動觸發（rising edge）通知 UI（參數為當下變動比例）。</summary>
    public event EventHandler<double>? MotionSignal;

    /// <summary>運動窗口關閉（含太短不成事件、Reset 丟棄）；事件規則 DO 跟隨模式據此放掉繼電器。</summary>
    public event EventHandler? MotionEnded;

    /// <summary>事件已寫入 alarm_events 後引發（呼叫端勿在 handler 內做重工作；此處於鎖內 raise）。</summary>
    public event EventHandler<AlarmEventRecord>? EventInserted;

    /// <summary>偵測幀數（診斷用）。</summary>
    public int FramesProcessed { get; private set; }

    /// <summary>送入取樣幀（呼叫端負責抽幀頻率，如每 250ms）。</summary>
    public void OnFrame(VideoFrame frame)
    {
        DateTime nowUtc;
        double ratio;
        lock (_gate)
        {
            FramesProcessed++;
            ratio = _detector.Update(frame);
            nowUtc = _utcNow();
            var motion = _detector.IsMotion(ratio);

            if (motion)
            {
                if (!_armed)
                {
                    _armed = true;
                    _armedUtc = nowUtc;
                    _peakRatio = ratio;
                    _firstMotionPixels = (byte[])frame.Pixels.Clone();
                    _firstMotionWidth = frame.Width;
                    _firstMotionHeight = frame.Height;
                    _snapshotReady = true;
                    MotionSignal?.Invoke(this, ratio);
                }

                _lastMotionUtc = nowUtc;
                _peakRatio = Math.Max(_peakRatio, ratio);
            }
            else if (_armed)
            {
                var sinceMotion = (nowUtc - _lastMotionUtc).TotalMilliseconds;
                if (sinceMotion >= CooldownMs)
                {
                    FinalizeLocked(nowUtc);
                }
            }
        }
    }

    /// <summary>停止前收尾：若仍在運動窗口內，立即以目前時間關閉事件。</summary>
    public void Flush()
    {
        lock (_gate)
        {
            if (_armed)
            {
                FinalizeLocked(_utcNow());
            }
        }
    }

    /// <summary>清空狀態（頻道切換／斷線重連）；進行中的運動窗口直接捨棄，不產生事件。</summary>
    public void Reset()
    {
        bool wasArmed;
        lock (_gate)
        {
            wasArmed = _armed;
            _armed = false;
            _snapshotReady = false;
            _detector.Reset();
        }

        if (wasArmed)
        {
            MotionEnded?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Dispose() => Flush();

    // 呼叫者須持鎖
    private void FinalizeLocked(DateTime resolvedUtc)
    {
        var duration = (resolvedUtc - _armedUtc).TotalMilliseconds;
        _armed = false;

        // 太短不成事件的窗口也要通知：跟隨模式的 DO 是「開始 ON、結束 OFF」，
        // 這裡不回報會讓繼電器停在 ON 直到下一次走動。
        MotionEnded?.Invoke(this, EventArgs.Empty);

        if (duration < MinEventMs)
        {
            _snapshotReady = false;
            return;
        }

        string? snapshotPath = null;
        if (_snapshotReady && (_firstMotionWidth > 0) && (_firstMotionHeight > 0) && _firstMotionPixels.Length > 0)
        {
            try
            {
                Directory.CreateDirectory(_snapshotDir);
                snapshotPath = Path.Combine(
                    _snapshotDir,
                    $"motion-{_channelId}-{_armedUtc:HHmmss}.bmp");
                BmpSnapshotWriter.Save(
                    new VideoFrame
                    {
                        Width = _firstMotionWidth,
                        Height = _firstMotionHeight,
                        Pixels = _firstMotionPixels,
                        TimestampUtc = _armedUtc,
                        PtsMs = 0,
                    },
                    snapshotPath);
            }
            catch (IOException)
            {
                snapshotPath = null;
            }
            catch (UnauthorizedAccessException)
            {
                snapshotPath = null;
            }
        }

        _snapshotReady = false;
        var id = _repo.Insert(
            _channelId,
            "motion",
            _armedUtc,
            snapshotPath,
            $"duration={duration:0}ms peak={_peakRatio:0%}");
        var end = _lastMotionUtc > _armedUtc ? _lastMotionUtc : resolvedUtc;
        _repo.UpdateEnd(id, end, snapshotPath);
        EventInserted?.Invoke(this, new AlarmEventRecord
        {
            Id = id,
            ChannelId = _channelId,
            EventType = "motion",
            StartUtc = _armedUtc,
            EndUtc = end,
            SnapshotPath = snapshotPath,
            Detail = $"duration={duration:0}ms peak={_peakRatio:0%}",
        });
    }
}