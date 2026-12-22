using System.Diagnostics;
using HeliVMS.Alarms;
using HeliVMS.Media;
using HeliVMS.Recording;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HeliVMS.Agent;

/// <summary>
/// 服務端事件偵測（§29）：Windows 服務接管錄影時，Event 模式的頻道要自己解碼跑移動偵測，
/// 才錄得到東西。
/// </summary>
/// <remarks>
/// <para>
/// 為什麼需要它：事件錄影的閘是「最近一次偵測事件後 N 秒內」（<see cref="RecordingScheduler.RegisterEvent"/>），
/// 而偵測（<c>MotionEventEngine</c>／AI）原本只在桌面跑——桌面關掉或服務搶下租約之後，
/// Event 模式的頻道就永遠等不到事件、一段都不錄（桌面自己也會顯示「事件模式」卻沒有檔案）。
/// </para>
/// <para>
/// 範圍刻意縮到最小：只挑 <see cref="EventDetectionPlan.ChannelsToWatch"/> 的頻道（Event 模式、
/// 啟用、有串流位址），用次流解 320 寬、每秒最多 4 幀（<c>MotionEventEngine</c> 只看 16×16 亮度格），
/// 事件寫進 <c>alarm_events</c> 後呼叫 <see cref="RecordingScheduler.RegisterEvent"/> 開錄。
/// 全時／排程／手動的頻道完全不受影響，不多花一顆 ffmpeg。
/// </para>
/// <para>
/// 每一輪重讀頻道表：操作員在桌面改模式／停用／換位址，下一個週期就生效（與錄影排程器同一節奏）。
/// 單一頻道的解碼失敗（連不上、解碼器掛掉）只影響那一台，不讓整支 worker 停擺——
/// 其他頻道的事件錄影還要繼續。
/// </para>
/// </remarks>
internal sealed class DetectionWorker : BackgroundService
{
    /// <summary>頻道表重讀與起停的週期。</summary>
    private static readonly TimeSpan ReconcileInterval = TimeSpan.FromSeconds(15);

    /// <summary>送進偵測引擎的最小間隔（4fps 取樣，與桌面的 <c>ChannelSession</c> 同一口徑）。</summary>
    private static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>解碼寬度：移動偵測只看 16×16 亮度格，解小一點省 CPU。</summary>
    private const int DecodeWidth = 320;

    private const int MaxFramesPerSecond = 4;

    private readonly SqliteStore _store;
    private readonly RecordingScheduler _scheduler;
    private readonly string _snapshotsRoot;
    private readonly ILogger<DetectionWorker> _logger;
    private readonly Dictionary<int, Session> _sessions = new();

    public DetectionWorker(
        SqliteStore store,
        RecordingScheduler scheduler,
        string snapshotsRoot,
        ILogger<DetectionWorker> logger)
    {
        _store = store;
        _scheduler = scheduler;
        _snapshotsRoot = snapshotsRoot;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Detection worker starting (interval {Interval})", ReconcileInterval);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                Reconcile();
            }
            catch (Exception ex)
            {
                // 單輪失敗（資料庫被鎖、頻道表讀不到）不該讓服務停擺：下一輪再試。
                _logger.LogWarning(ex, "Detection reconcile failed; will retry next interval");
            }

            try
            {
                await Task.Delay(ReconcileInterval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        await StopAllAsync().ConfigureAwait(false);
        _logger.LogInformation("Detection worker stopped");
    }

    /// <summary>把正在跑的偵測會話對齊到目前的頻道表（新開的要起、不要的收掉）。</summary>
    private void Reconcile()
    {
        var channels = new ChannelRepository(_store).List();
        var wanted = EventDetectionPlan.ChannelsToWatch(channels);
        var wantedIds = wanted.Select(c => c.Id).ToHashSet();

        foreach (var id in _sessions.Keys.Where(id => !wantedIds.Contains(id)).ToList())
        {
            StopSession(id);
        }

        foreach (var channel in wanted)
        {
            if (_sessions.ContainsKey(channel.Id))
            {
                continue;
            }

            try
            {
                StartSession(channel);
            }
            catch (Exception ex)
            {
                // 單一頻道起不來（位址壞掉、ffmpeg 找不到）只影響那一台。
                _logger.LogWarning(ex, "Detection session failed to start for channel {ChannelId}", channel.Id);
            }
        }
    }

    private void StartSession(ChannelInfo channel)
    {
        var url = EventDetectionPlan.DecodeUrlOf(channel);
        if (url is null)
        {
            return;
        }

        var client = new RtspClient(url, hwAccel: ReadHwAccel())
        {
            MaxFramesPerSecond = MaxFramesPerSecond,
        };
        var engine = new MotionEventEngine(
            channel.Id,
            new AlarmEventRepository(_store),
            _snapshotsRoot,
            channel.MotionSensitivity,
            motionMask: HeliVMS.Shared.MotionMask.Parse(channel.MotionMask));

        // 事件寫進 alarm_events 之後，這裡負責把「剛剛有事件」告訴錄影排程器——
        // 少了這一行，Event 模式的頻道就算偵測到移動也永遠不會開錄。
        engine.EventInserted += (_, record) =>
        {
            try
            {
                _scheduler.RegisterEvent(channel.Id, record.StartUtc);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "RegisterEvent failed for channel {ChannelId}", channel.Id);
            }
        };

        var clock = Stopwatch.StartNew();
        var lastFrameMs = -1_000L;
        client.FrameDecoded += (_, frame) =>
        {
            var now = clock.ElapsedMilliseconds;
            if (now - lastFrameMs < FrameInterval.TotalMilliseconds)
            {
                return;
            }

            lastFrameMs = now;
            try
            {
                engine.OnFrame(frame);
            }
            catch (Exception ex)
            {
                // 偵測引擎的單幀例外不該讓解碼執行緒整個炸掉。
                _logger.LogWarning(ex, "Motion detection failed for channel {ChannelId}", channel.Id);
            }
        };

        _sessions[channel.Id] = new Session(client, engine);
        _ = client.SetDecodeWidthAsync(DecodeWidth);
        _ = client.StartAsync();
        _logger.LogInformation("Detection session started for channel {ChannelId}", channel.Id);
    }

    private void StopSession(int channelId)
    {
        if (!_sessions.Remove(channelId, out var session))
        {
            return;
        }

        try
        {
            session.Engine.Flush();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Motion detection flush failed for channel {ChannelId}", channelId);
        }

        _ = session.Client.StopAsync();
        session.Engine.Dispose();
        _logger.LogInformation("Detection session stopped for channel {ChannelId}", channelId);
    }

    private async Task StopAllAsync()
    {
        foreach (var id in _sessions.Keys.ToList())
        {
            StopSession(id);
        }

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>硬體解碼設定（<c>decode.hwaccel</c>）；讀不到＝軟解（<c>null</c>）。</summary>
    private string? ReadHwAccel()
    {
        try
        {
            return RtspClient.NormalizeHwAccel(new SettingsRepository(_store).Get("decode.hwaccel"));
        }
        catch (Exception)
        {
            return null;
        }
    }

    private sealed record Session(RtspClient Client, MotionEventEngine Engine);
}
