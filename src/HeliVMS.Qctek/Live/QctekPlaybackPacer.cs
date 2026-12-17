namespace HeliVMS.Qctek.Live;

/// <summary>
/// 一回 pacing 的錨點：某一輪（新來源、SEEKFILE、換段、續讀）第一格的
/// <c>(牆鐘時刻, 錄影時刻)</c>。之後每一格都相對這一個點放行，不看絕對時刻——
/// 歷史錄影的時刻可能是幾小時前，直接和牆鐘比會全部當成「早就到期」而全速送出。
/// </summary>
public readonly record struct QctekPlaybackPaceAnchor(DateTime WallUtc, DateTime FrameUtc);

/// <summary>某一格該等多久（毫秒）以及這一格之後要沿用的錨點。</summary>
public readonly record struct QctekPlaybackPaceDecision(QctekPlaybackPaceAnchor Anchor, int WaitMs);

/// <summary>
/// 回放通道的 1× 節奏（純函式）。
/// </summary>
/// <remarks>
/// <para>
/// <b>為什麼伺服器要自己做 pacing。</b>QCC 的遠端回放是一格一 <c>READFILE</c> 的 pull 協定，
/// 但縮小轉碼（<c>qctek.playback_max_height&gt;0</c>）刻意不帶 <c>-re</c>（<c>-ss</c> 之後
/// 帶 <c>-re</c> 會按即時速度等丟棄影格，首格 8.6 秒；見 <see cref="QctekSourceArguments"/>）。
/// 沒有 <c>-re</c> 時 QCC 單路解碼很便宜，一輪接一輪拉取，實測 2026-12-17 單路 172.5／
/// 145.8 幀/秒、5 秒送 864 格、內容推進 112 秒（約 22× 快轉）；十格因為 QCC 自己解不動
/// 才剛好接近正常速度。所以 pacing 放在伺服器端，且只依<b>影格自己的錄影時刻</b>與錨點
/// 的相對差決定等待，不能看名目 fps（實際檔案有 12.5fps、30fps 混用與停頓）。
/// </para>
/// <para>
/// <b>初始領先 3 秒（<see cref="DefaultLeadMs"/>）。</b>QCC 每條通道預緩衝
/// <c>GetPoolUnitLength() = 0x30</c>＝48 格（見 docs/QCC-PLAYBACK-REVERSE-ENGINEERING.md §2）。
/// 第一輪先放行 3 秒內容讓它的池子填滿，之後才以 1× 放行；不先給領先，QCC 每一輪
/// 都要等下一格才開始解，畫面會卡在啟動抖動上。每輪第一格記 <c>(牆鐘, 影格時刻)</c>，
/// 該格等待為 0、內容前 3 秒內的其他格也立即放行。
/// </para>
/// <para>
/// <b>牆鐘已晚於到期時刻就不等。</b>解碼慢了一拍或有一段時間沒拉（QCC 自己的解碼／
/// <c>ReadAllChannels</c> 的 <c>Sleep(100)</c>）時，一旦落後就不補等也不追趕，直接送；
/// 否則一個小落後會變成每格前面再睡一次，永遠追不回來。
/// </para>
/// <para>
/// <b>單格等待上限 5 秒（<see cref="DefaultMaxWaitMs"/>）並重錨。</b>攝影機停頓或換段會讓
/// 相鄰影格的錄影時刻差好幾十秒；照公式等於把整條連線掛幾十秒。等滿上限就送這一格，
/// 並把錨點移到「這一格在等滿之後正好到期」的位置，後面的影格才恢復 1× 間隔而不是
/// 因為牆鐘仍落後而連環全送。
/// </para>
/// <para>
/// 倒退的影格時刻（重複／亂序時間戳）算出負等待，直接視為 0；單調性由
/// <c>FrameReader.Monotonic</c> 保證，這裡不重複修時戳。
/// </para>
/// </remarks>
public static class QctekPlaybackPacer
{
    /// <summary>每輪初始放行的內容長度（毫秒）：約 QCC 48 格預緩衝池。</summary>
    public const int DefaultLeadMs = 3000;

    /// <summary>單格最大等待（毫秒）：攝影機停頓造成的大跳躍不能把連線掛住。</summary>
    public const int DefaultMaxWaitMs = 5000;

    /// <summary>等待期間檢查對端命令的節奏（毫秒）。</summary>
    public const int DefaultPollMs = 50;

    /// <summary>
    /// 算出送出 <paramref name="frameUtc"/> 這一格之前要等多久。
    /// </summary>
    /// <param name="frameUtc">這一格的錄影時刻（FRAM 要蓋的那個時刻）。</param>
    /// <param name="wallUtc">現在牆鐘（正式路徑是 <see cref="DateTime.UtcNow"/>）。</param>
    /// <param name="anchor">這一輪的錨點；<see langword="null"/>＝這一輪第一格，建立錨點。</param>
    /// <param name="leadMs">初始領先（毫秒），內容相對第一格不超過這麼多都立即放行。</param>
    /// <param name="maxWaitMs">單格等待上限（毫秒），超過就等滿並重錨。</param>
    public static QctekPlaybackPaceDecision Decide(
        DateTime frameUtc,
        DateTime wallUtc,
        QctekPlaybackPaceAnchor? anchor,
        int leadMs = DefaultLeadMs,
        int maxWaitMs = DefaultMaxWaitMs)
    {
        if (anchor is not { } current)
        {
            return new QctekPlaybackPaceDecision(
                new QctekPlaybackPaceAnchor(wallUtc, frameUtc), 0);
        }

        var dueUtc = current.WallUtc
            + (frameUtc - current.FrameUtc)
            - TimeSpan.FromMilliseconds(leadMs);
        var wait = dueUtc - wallUtc;
        if (wait <= TimeSpan.Zero)
        {
            return new QctekPlaybackPaceDecision(current, 0);
        }

        if (wait > TimeSpan.FromMilliseconds(maxWaitMs))
        {
            // 這一格等滿 maxWaitMs 才送出；錨點移到讓這一格的到期時刻正好是
            // 「現在 + maxWaitMs」，後續影格便從這個新點恢復 1× 間隔。
            var reanchored = new QctekPlaybackPaceAnchor(
                wallUtc.AddMilliseconds(maxWaitMs + leadMs), frameUtc);
            return new QctekPlaybackPaceDecision(reanchored, maxWaitMs);
        }

        // 向上取整：少睡 1ms 會讓下一輪再算一次 1ms，白多一次迴圈。
        return new QctekPlaybackPaceDecision(current, (int)Math.Ceiling(wait.TotalMilliseconds));
    }
}

/// <summary>
/// 回放通道 pacing 的執行期參數與副作用注入（牆鐘／睡眠）。
/// 正式路徑用 <see cref="RealTime"/>；測試注入不真正等待的時鐘與睡眠，
/// 讓既有行為測試維持原本的速度、新 pacing 測試能確定性地驗等待量。
/// </summary>
public sealed class QctekPlaybackPacing
{
    /// <summary>正式路徑：UTC 牆鐘與真正的 <see cref="Thread.Sleep(int)"/>。</summary>
    public static QctekPlaybackPacing RealTime { get; } = new();

    /// <summary>每輪初始領先（毫秒）。</summary>
    public int LeadMs { get; init; } = QctekPlaybackPacer.DefaultLeadMs;

    /// <summary>單格等待上限（毫秒）。</summary>
    public int MaxWaitMs { get; init; } = QctekPlaybackPacer.DefaultMaxWaitMs;

    /// <summary>等待期間檢查對端命令的節奏（毫秒）。</summary>
    public int PollMs { get; init; } = QctekPlaybackPacer.DefaultPollMs;

    /// <summary>牆鐘來源（測試用模擬時鐘）。</summary>
    public Func<DateTime> Clock { get; init; } = static () => DateTime.UtcNow;

    /// <summary>睡眠（測試用不真正等待的實作；以毫秒為單位）。</summary>
    public Action<int> Sleep { get; init; } = static ms => Thread.Sleep(ms);
}
