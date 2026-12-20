namespace HeliVMS.Alarms;

/// <summary>
/// 同一條事件規則的 SOP 動作群組同時只跑一輪（§21）。
/// </summary>
/// <remarks>
/// 事件規則的動作群組可能含延遲（例：播音 2 秒後才帶畫面），而智慧分析事件（ai_person、
/// motion）在幾秒內可以連續來好幾筆；沒有這道閘，前一輪還在等延遲時第二輪就疊上去，
/// 播音重疊、PTZ 指令互相打斷、繼電器被來回切。這裡的語意與 IO 連動的
/// <c>retrigger_sec</c> 同向：前一輪還在跑就略過這一筆（呼叫端寫一行日誌），不排隊。
/// 不同規則各跑各的，互不影響。
/// </remarks>
public sealed class SopGroupRunGuard
{
    private readonly HashSet<long> _running = [];
    private readonly object _gate = new();

    /// <summary>取得這條規則的執行權；已在執行中回 false（呼叫端必須略過，不可再呼叫 <see cref="Exit"/>）。</summary>
    public bool TryEnter(long ruleId)
    {
        lock (_gate)
        {
            return _running.Add(ruleId);
        }
    }

    /// <summary>這一輪跑完（不論成功或失敗）釋放執行權。</summary>
    public void Exit(long ruleId)
    {
        lock (_gate)
        {
            _running.Remove(ruleId);
        }
    }

    /// <summary>這條規則目前是否有一輪在跑（診斷用）。</summary>
    public bool IsRunning(long ruleId)
    {
        lock (_gate)
        {
            return _running.Contains(ruleId);
        }
    }
}
