namespace HeliVMS.Qctek.Live;

/// <summary>開流前對 ffprobe 探測的處置（見 <see cref="QctekLiveProbePlanner.Resolve"/>）。</summary>
public enum QctekLiveProbePlan
{
    /// <summary>快取還在效期內：直接用快取結果決定音訊與 remux/轉碼，不碰 ffprobe。</summary>
    UseCached,

    /// <summary>沒有快取但需要音訊答案：必須等探測。對沒有音軌的來源掛
    /// <c>-map 0:a:0</c> 會讓 ffmpeg 直接結束——整路連畫面都沒有，所以這 1–3 秒省不得。</summary>
    BlockAndProbe,

    /// <summary>沒有快取、也沒開收音：不等探測，fail-open 先 remux（H.264 來源直接可播）；
    /// 背景把探測補進快取。若來源其實不是 H.264，第一次開流會以
    /// 「h264 muxer supports only codec h264」結束，重試時快取已有 codec、改走即時轉碼。
    /// 換到的是：第一次開流不用為每路多開一條 ffprobe 的 RTSP 工作階段、也不用多等 1–3 秒。</summary>
    FailOpenAndProbeLater,
}

/// <summary>
/// 即時影像來源建立前「要不要等 ffprobe」的唯一決策點。
/// </summary>
/// <remarks>
/// <para>
/// 為什麼這個決策要抽成純函式：探測是<b>阻塞</b>的（1–3 秒、開一條攝影機 RTSP 工作階段），
/// 而來源建立只在「收音打開時」真的需要探測答案——影像編碼可以 fail-open（remux 失敗會在
/// stderr 留下明確訊息，重試時用已補進快取的 codec 改轉碼）。決策寫錯方向的症狀很安靜：
/// 每路多等 1–3 秒、每路多開一條攝影機工作階段，畫面完全正常，只有第一次開流的延遲看得出來。
/// </para>
/// </remarks>
public static class QctekLiveProbePlanner
{
    public static QctekLiveProbePlan Resolve(bool hasFreshCachedProbe, bool listenEnabled)
    {
        if (hasFreshCachedProbe)
        {
            return QctekLiveProbePlan.UseCached;
        }

        return listenEnabled
            ? QctekLiveProbePlan.BlockAndProbe
            : QctekLiveProbePlan.FailOpenAndProbeLater;
    }
}
