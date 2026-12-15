namespace HeliVMS.Shared;

/// <summary>
/// 一個可以放鏡像牆的螢幕。<see cref="DeviceName"/> 是 Windows 的裝置名（<c>\\.\DISPLAY2</c>），
/// 其餘欄位是工作區的<b>實體像素</b>，直接來自 <c>System.Windows.Forms.Screen</c>。
/// </summary>
/// <remarks>
/// 只帶「放哪裡」需要的事實：主螢幕留給主牆，鏡像牆只放非主螢幕，所以這裡不需要解析度、
/// 縮放比例或更新率——那些會讓這個純函式多出一個沒有行為測試的換算層。
/// </remarks>
public sealed record MirrorScreenInfo(string DeviceName, bool IsPrimary, int Left, int Top, int Width, int Height);

/// <summary>第 <see cref="Index"/> 面鏡像牆要放的螢幕；<see cref="Screen"/> 為 <see langword="null"/>＝沒有螢幕可放。</summary>
public sealed record MirrorWindowPlacement(int Index, MirrorScreenInfo? Screen)
{
    /// <summary>有螢幕可放（否則這一面必須關掉，不能縮在主螢幕上蓋住主牆）。</summary>
    public bool HasScreen => Screen is not null;
}

/// <summary>
/// 多螢幕鏡像牆的派置決策（純函式）：每一面鏡像牆該去哪一個螢幕。
/// </summary>
/// <remarks>
/// <para>
/// <b>為什麼不是每個窗自己挑「第一個非主螢幕」</b>：只有一面鏡像牆時那樣寫剛好正確，第二面
/// 出現時兩個窗會同時挑到同一個螢幕——症狀是「兩面牆疊在一起，其中一面永遠看不到」，
/// 沒有錯誤訊息，而且拔插一次之後連哪一面在上面都不固定。派置必須由一個地方統籌，
/// 才知道「這個螢幕被誰拿走了」。
/// </para>
/// <para>
/// <b>記住的螢幕優先於順序</b>：操作員把大門那一面放在左邊的 27 吋、把停車場放在右邊，
/// 這個對應不該因為 Windows 換了顯示器編號或重開機而對調。所以每個窗記住自己的
/// <see cref="MirrorScreenInfo.DeviceName"/>，還在就留在原地。
/// </para>
/// <para>
/// <b>被拔掉的螢幕不回退到主螢幕</b>：主螢幕上多一塊鏡像縮圖會蓋住主牆，操作員看到的是
/// 「主畫面多了奇怪的圖」，而真正該發生的是那一面消失（設定仍保留，螢幕接回來就能恢復）。
/// </para>
/// <para>
/// 抽成純函式是為了能行為測試：桌面端沒有 WPF 執行期測試，而拔插／編號改變／兩個窗記住同一
/// 個螢幕這些情況，正是「寫起來像對的、現場才會發現」的地方。
/// </para>
/// </remarks>
public static class MirrorWindowPlanner
{
    /// <summary>
    /// 最多幾面鏡像牆。每格是一張 <c>WriteableBitmap</c>（不花解碼，花貼圖），
    /// 而實務上「主螢幕＋4 面」已經是一台機器接滿 5 個輸出的極端情況；
    /// 沒有上限的話，一個設定檔寫壞就能在校閱前開出十幾個全螢幕窗。
    /// </summary>
    public const int MaxWindows = 4;

    /// <summary>
    /// 決定每一面鏡像牆要放的螢幕。回傳的筆數＝呼叫端要求的牆數（<paramref name="rememberedDeviceNames"/>
    /// 的長度），最多 <see cref="MaxWindows"/> 筆；第 i 筆對應第 i 面牆，
    /// <see cref="MirrorWindowPlacement.Screen"/> 為 <see langword="null"/> 表示那個位置沒有螢幕可用
    /// （該面牆要關閉）。
    /// </summary>
    /// <param name="screens">目前所有螢幕（含主螢幕；主螢幕不會被指派）。</param>
    /// <param name="rememberedDeviceNames">
    /// 每一面牆上一次所在的螢幕裝置名（可為 <see langword="null"/>、可為不再存在的名字）。
    /// 這個清單的長度就是「要幾面牆」——呼叫端想知道「再開一面放得下嗎」時，多傳一個 <c>null</c>
    /// 進來看最後一筆即可。
    /// </param>
    public static IReadOnlyList<MirrorWindowPlacement> Plan(
        IReadOnlyList<MirrorScreenInfo> screens,
        IReadOnlyList<string?> rememberedDeviceNames)
    {
        // 候選依「非主螢幕」的原始順序：Windows 給的順序就是顯示器設定裡的排列，
        // 而操作員認得的也是那個順序（左到右）。
        var candidates = screens.Where(screen => !screen.IsPrimary).ToArray();
        var count = Math.Min(rememberedDeviceNames.Count, MaxWindows);
        var claimed = new HashSet<string>(StringComparer.Ordinal);
        var planned = new MirrorScreenInfo?[count];

        // 第一輪：記住的螢幕還在就留在原地。只認未被別人拿走的那一個——兩個窗記住同一個
        // 螢幕（複製過設定檔、或操作員手動搬過窗）時，第一個留下，第二個去下一個空位，
        // 而不是兩面牆疊在同一個螢幕上。
        for (var index = 0; index < count; index++)
        {
            var remembered = rememberedDeviceNames[index];
            if (string.IsNullOrWhiteSpace(remembered))
            {
                continue;
            }

            // 那個螢幕不在了（或變成主螢幕）就留給下一輪遞補，不要拿一個不存在的名字佔位。
            var match = candidates.FirstOrDefault(
                screen => string.Equals(screen.DeviceName, remembered, StringComparison.Ordinal));
            if (match is null || !claimed.Add(match.DeviceName))
            {
                continue;
            }

            planned[index] = match;
        }

        // 第二輪：其餘的牆照順序遞補還沒被拿走的螢幕。
        for (var index = 0; index < count; index++)
        {
            if (planned[index] is not null)
            {
                continue;
            }

            var free = candidates.FirstOrDefault(screen => !claimed.Contains(screen.DeviceName));
            if (free is null)
            {
                break;
            }

            claimed.Add(free.DeviceName);
            planned[index] = free;
        }

        return planned
            .Select((screen, index) => new MirrorWindowPlacement(index, screen))
            .ToArray();
    }
}
