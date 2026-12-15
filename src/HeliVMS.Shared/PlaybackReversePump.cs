using HeliVMS.Shared.Models;

namespace HeliVMS.Shared;

/// <summary>倒轉的下一步：要顯示哪一段的第幾秒，以及是否已經退回當日開頭。</summary>
/// <param name="Landing">落點（與方向鍵跳轉共用同一份落點規則）。</param>
/// <param name="ReachedStart">已經在當日第一段的開頭：UI 該停在這一格並關掉倒轉，不要繞回最後一段。</param>
public readonly record struct ReverseStep(PlaybackSeekPlanner.Landing Landing, bool ReachedStart);

/// <summary>
/// 倒轉播放的節奏與落點（純函式）。QCV8001 的回放引擎把「快／慢／★倒★／逐格」並列為同一組
/// 播放能力（`QC_Player` 的 `CQC_MultiPlayer`／`CQC_UnitPlayer`，見 `docs/PLAYBACK-ALIGNMENT.md`），
/// 我們長年只有正向——這一支補上「倒」，而且刻意不自己發明落點規則。
/// </summary>
/// <remarks>
/// <para>
/// <b>倒轉不是把速度設成負數。</b> 解碼器只能從關鍵影格往後解，`-ss` 一次就是一次新的解碼
/// 起點；「負速度連續播放」在檔案層做不到（`-vf reverse` 要把整段緩衝進記憶體，一段 60 秒的
/// 1080p 就是 GB 級）。NVR 的倒轉實務上是<b>往回跳著看</b>：每個節拍往後退一小段、顯示那一格，
/// 連續起來就是倒著走。所以這裡輸出的是「下一個落點」，由 UI 用既有的逐格／起播路徑顯示。
/// </para>
/// <para>
/// <b>落點一律走 <see cref="PlaybackSeekPlanner.Resolve"/>（<c>forward: false</c>）。</b>
/// 段內倒退、跨過空隙回到前一段尾端、「已退到第一段之前就停在開頭」，這三件事方向鍵早就
/// 定義好了；倒轉自己再寫一份遲早會在接縫或空隙上給出不同答案（時間軸上明明有那段錄影，
/// 倒轉卻跳過它）。
/// </para>
/// <para>
/// <b>步長與速度的關係</b>：UI 每 250ms 問一次下一步，所以「1×」＝每步倒退 0.25 秒影片
/// ＝每秒倒退 1 秒影片；4× ＝每步 1 秒。夾在 0.25–4 秒之間：比 0.25 秒小就小於一般影格
/// 間距（會停在原地）、比 4 秒大就一次跳掉整個 GOP 以上（倒轉會看起來像在亂跳）。
/// </para>
/// </remarks>
public static class PlaybackReversePump
{
    /// <summary>UI 的倒轉節拍（秒）：每 250ms 一步，也就是每秒 4 步。</summary>
    public const double TickSeconds = 0.25;

    /// <summary>單步最小倒退量（秒）：小於一般影格間距就會停在原地。</summary>
    public const double MinimumStepSeconds = 0.25;

    /// <summary>單步最大倒退量（秒）：再大就會一次跳過整個 GOP 以上。</summary>
    public const double MaximumStepSeconds = 4.0;

    /// <summary>速度下拉支援的範圍（倍率）；超出或非法值一律當 1×。</summary>
    private const double MinSpeed = 0.5;
    private const double MaxSpeed = 16;

    /// <summary>
    /// 連續跳過幾個節拍就放棄倒轉：8 × 250ms ＝ 2 秒。
    /// </summary>
    /// <remarks>
    /// seek 比節拍慢時（大檔、磁碟忙、遠端來源），連發 <c>PlayFrom</c> 只會互相打斷——
    /// 每一步都把上一步的 session 停掉再開一個，畫面反而什麼都看不到。所以上一步的首幀還沒到
    /// 就跳過本節拍；但也不能無限等下去（檔案損壞時首幀永遠不會到），連續跳過 2 秒就收工並說原因。
    /// </remarks>
    public const int MaxSkippedBeats = 8;

    /// <summary>本節拍該不該發步：上一步的首幀還沒到就跳過（<paramref name="previousStepArrived"/>＝沒有在等）。</summary>
    public static bool ShouldSkipBeat(bool previousStepArrived) => !previousStepArrived;

    /// <summary>連續跳過的節拍是否已達放棄門檻。</summary>
    public static bool ShouldGiveUp(int consecutiveSkippedBeats) => consecutiveSkippedBeats >= MaxSkippedBeats;

    /// <summary>
    /// 倒轉等待上限（秒）：至少 <see cref="MaxSkippedBeats"/> 拍（2 秒）；大格數的總覽牆
    /// 沿用排程核心的容差（<c>PlaybackSyncPlanner.OverviewDriftToleranceSeconds</c>＝30 秒）——
    /// 只解關鍵影格的那一格本來就要等一個 GOP（實測 2–20 秒）才換一張，用 2 秒判定等於
    /// 每一拍都把剛起好的 ffmpeg 再殺一次，畫面永遠起不來。
    /// </summary>
    /// <param name="toleranceSeconds">這一版面的對時容差（秒）；非有限值或負值視為 0。</param>
    public static double WaitSeconds(double toleranceSeconds)
        => Math.Max(
            MaxSkippedBeats * TickSeconds,
            double.IsFinite(toleranceSeconds) && toleranceSeconds > 0 ? toleranceSeconds : 0);

    /// <summary>依容差決定的放棄門檻：連續跳過 <see cref="WaitSeconds"/> 秒就停（見該方法）。</summary>
    public static bool ShouldGiveUp(int consecutiveSkippedBeats, double toleranceSeconds)
        => consecutiveSkippedBeats * TickSeconds >= WaitSeconds(toleranceSeconds);

    /// <summary>
    /// 多路同步倒轉的一拍閘（A2 決策 A：<b>全體變慢但對齊</b>）：每一格都已經顯示到落點附近，
    /// 才准再往回退一步——最慢的那一格定調，快的等它。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 為什麼不能只看主畫面：母鐘每退一步就把每一格重新起播（<c>SyncPanes(force: true)</c>），
    /// 而每一格的 ffmpeg 啟動時間不同。主畫面到了就再退一步，等於在慢的那一格還沒出第一張
    /// 影格前就把它殺掉重開——反覆下去那一格永遠沒有畫面，而其他格看起來正常，日誌也乾淨。
    /// </para>
    /// <para>
    /// 容差沿用排程核心那一份：一般版面 0.4 秒、只解關鍵影格的總覽牆 30 秒
    /// （關鍵影格天生落後母鐘一個 GOP，用 0.4 秒判定會讓那一格永遠算「沒到」）。
    /// </para>
    /// </remarks>
    /// <param name="paneInstants">
    /// 每一格畫面上的時刻（絕對）；<c>null</c>＝這一格還沒有影格（還在等第一張）。
    /// 落點沒有錄影、因此沒有畫面要等的格，呼叫端不要放進來。
    /// </param>
    /// <param name="targetUtc">這一拍的落點（母鐘的位置）。</param>
    /// <param name="toleranceSeconds">容差（秒）；非有限值或負值視為 0（必須完全等於落點）。</param>
    /// <returns><c>true</c>＝每一格都到了（含沒有任何格要等的情況）。</returns>
    public static bool GroupArrived(
        IEnumerable<DateTime?> paneInstants,
        DateTime targetUtc,
        double toleranceSeconds)
    {
        ArgumentNullException.ThrowIfNull(paneInstants);
        var tolerance = double.IsFinite(toleranceSeconds) && toleranceSeconds > 0 ? toleranceSeconds : 0;

        foreach (var instant in paneInstants)
        {
            if (instant is not { } shown)
            {
                return false;
            }

            if (Math.Abs((shown - targetUtc).TotalSeconds) > tolerance)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>單步倒退的影片秒數：速度倍率 × 節拍，夾在允許範圍內。</summary>
    public static double StepSeconds(double speed)
    {
        var multiplier = double.IsFinite(speed) && speed > 0 ? speed : 1;
        var clamped = Math.Clamp(multiplier, MinSpeed, MaxSpeed);
        return Math.Clamp(clamped * TickSeconds, MinimumStepSeconds, MaximumStepSeconds);
    }

    /// <summary>
    /// 算出倒轉的下一步；沒有可播的段時回 <see langword="null"/>。
    /// </summary>
    /// <param name="segments">當日可播的段（允許未排序）。</param>
    /// <param name="playheadUtc">目前播放頭的絕對時刻。</param>
    /// <param name="speed">速度倍率（正數；<c>1</c>＝每秒倒退 1 秒影片）。</param>
    public static ReverseStep? Next(
        IReadOnlyList<SegmentRecord> segments,
        DateTime playheadUtc,
        double speed)
    {
        ArgumentNullException.ThrowIfNull(segments);
        if (segments.Count == 0)
        {
            return null;
        }

        var target = playheadUtc.AddSeconds(-StepSeconds(speed));
        if (PlaybackSeekPlanner.Resolve(segments, target, forward: false) is not { } landing)
        {
            return null;
        }

        // 「已到開頭」＝落點就在當日第一段的第 0 秒。判斷放在這裡而不是 UI：UI 若自己比對，
        // 很容易寫成「播放頭 <= 第一段起點」而漏掉「目標已越過第一段、被吸附回開頭」那一種。
        var first = segments.OrderBy(s => s.StartUtc).First();
        var atStart = landing.Segment.Id == first.Id && landing.OffsetSeconds <= 0;
        return new ReverseStep(landing, atStart);
    }
}
