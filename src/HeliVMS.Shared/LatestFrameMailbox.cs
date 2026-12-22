namespace HeliVMS.Shared;

/// <summary>
/// 「最新影格優先」的信箱（§36）：解碼執行緒一直放進新影格、UI 執行緒每次只畫手上最新的那一張。
/// </summary>
/// <remarks>
/// <para>
/// 為什麼需要它：高倍速（4× 以上）時解碼一秒吐幾百張影格，而 UI 每畫一張都要複製整幅畫面
/// （1080p 約 6MB）再讓 WPF 畫——畫不完就全部排在 Dispatcher 佇列裡，結果是「每一張都畫、
/// 但畫面永遠落後」，16× 和 2× 看起來一樣。改成只畫最新的一張，時間由影格的 PTS 決定，
/// 倍速才真的看得出來（少畫中間幾張，不是掉時間）。
/// </para>
/// <para>
/// 用法：<see cref="Post"/> 回 true 時呼叫端排一次 UI 繪製；UI 每次用 <see cref="Take"/> 取
/// 最新一張；畫完叫 <see cref="Complete"/>，回 true 表示期間又來了新影格、要再排一次。
/// </para>
/// </remarks>
public sealed class LatestFrameMailbox<T>
    where T : class
{
    private T? _latest;
    private int _scheduled;

    /// <summary>放入最新影格（蓋掉還沒被取走的舊影格）；回 true＝要排一次 UI 繪製。</summary>
    public bool Post(T frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        Volatile.Write(ref _latest, frame);
        return Interlocked.Exchange(ref _scheduled, 1) == 0;
    }

    /// <summary>取走目前最新的影格（沒有回 null）。</summary>
    public T? Take() => Interlocked.Exchange(ref _latest, null);

    /// <summary>這一輪畫完了：清掉排程旗標；期間又來了新影格就回 true（呼叫端要再排一次）。</summary>
    public bool Complete()
    {
        Interlocked.Exchange(ref _scheduled, 0);
        if (Volatile.Read(ref _latest) is null)
        {
            return false;
        }

        return Interlocked.Exchange(ref _scheduled, 1) == 0;
    }
}
