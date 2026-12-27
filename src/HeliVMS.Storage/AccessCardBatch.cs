namespace HeliVMS.Storage;

/// <summary>
/// 卡片批次動作的共用規則（§183 API／§191 桌面）：延長到期日的天數範圍與新到期日計算。
/// 延長＝max(now, 原到期日) + days（已過期的從現在起算、未過期的往後加）；
/// 沒設到期日（不設限）的卡回 null，呼叫端視為該筆失敗，不偷偷加上限。
/// </summary>
public static class AccessCardBatchPolicy
{
    /// <summary>延長天數下限（§183）。</summary>
    public const int MinExtendDays = 1;

    /// <summary>延長天數上限（§183）。</summary>
    public const int MaxExtendDays = 3650;

    /// <summary>延長天數是否在允許範圍（1–3650）。</summary>
    public static bool IsValidExtendDays(int days) => days >= MinExtendDays && days <= MaxExtendDays;

    /// <summary>算出延長後到期日；<paramref name="currentValidToUtc"/> 為 null 時回 null。</summary>
    public static DateTime? ExtendTo(DateTime? currentValidToUtc, DateTime nowUtc, int days)
    {
        if (currentValidToUtc is not { } current)
        {
            return null;
        }

        var basis = current > nowUtc ? current : nowUtc;
        return basis.AddDays(days);
    }
}
