namespace HeliVMS.Storage;

/// <summary>
/// 門禁 DO 橋接的脈衝秒數解析（§147）：決定「io 規則的輸出秒數」與「門的開門時間」誰優先。
/// </summary>
/// <remarks>
/// 優先順序（寫進 docs §147）：
/// <list type="number">
/// <item>規則明確設定了秒數（<c>output_seconds</c>／<c>DoSeconds</c> &gt; 0）→ 用規則的值（明確設定優先）；</item>
/// <item>規則沒設（0／未填）而該 DO 埠綁了門禁（<c>terminal_token = access-door:{id}</c>）→ 用該門的 <c>open_seconds</c>；</item>
/// <item>兩者都沒有 → 回 0（維持舊行為：不排自動復歸）。</item>
/// </list>
/// </remarks>
public static class AccessDoorPulseResolver
{
    /// <summary>解析脈衝秒數；回 0 代表「沒有脈衝秒數可用」（沿用呼叫端的非脈衝路徑）。</summary>
    public static int Resolve(int ruleSeconds, int? doorOpenSeconds)
        => ruleSeconds > 0
            ? ruleSeconds
            : doorOpenSeconds is > 0 ? doorOpenSeconds.Value : 0;
}
