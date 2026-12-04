namespace HeliVMS.Qctek.Nemo;

/// <summary>
/// 診斷日誌裡的頻道標籤＝<b>攝影機名稱</b>（操作員認得的名字），名稱缺席時才退回 <c>#序號</c>。
/// <para>
/// 現場調閱 <c>%TEMP%\helivms-qctek.log</c> 時，一行「頻道 4」「ch4」對不出任何一台
/// 攝影機——QCC 介面與監看牆顯示的都是名稱，而這幾行正是判斷「哪一台沒畫面、哪一台
/// 在丟影格、哪一台的回放日曆沒有方格」唯一的證據。名稱的來源只有一個
/// （<see cref="IQctekDeviceContext.ChannelNames"/>，與 <see cref="IQctekDeviceContext.ChannelCount"/>、
/// 位圖 bit 同一個排序），所以標籤的規則也只能有一份：即時影像、回放目錄摘要、回放通道
/// 共用這裡，才不會出現「同一台在兩個日誌檔裡叫兩個名字」。
/// </para>
/// <para>
/// 名稱必須先<b>快照</b>再用於逐幀／每秒的路徑：它來自 SQLite，33 ms 的 tick 執行緒
/// 每幀去讀磁碟，畫面上就是「一開即時監看就卡一下」，而日誌乾淨得看不出原因。
/// </para>
/// </summary>
public static class QctekChannelLabels
{
    /// <summary>
    /// 連線（或一次回放）開始時快照一次頻道名稱。查不到（資料庫忙碌、頻道表正在改）
    /// 回空陣列：名稱只是診斷文字，不能讓一條影像或回放連線失敗。
    /// </summary>
    public static string[] Snapshot(IQctekDeviceContext context)
    {
        try
        {
            var names = context.ChannelNames;
            var copy = new string[names.Count];
            for (var i = 0; i < copy.Length; i++)
            {
                copy[i] = names[i];
            }

            return copy;
        }
        catch (Exception)
        {
            return [];
        }
    }

    /// <summary>
    /// 標籤。<paramref name="labels"/> 為 <c>null</c>、序號越界或名稱是空白時退回
    /// <c>#序號</c>：那一行仍然要指得出是哪一路，「不知道是哪一台」比顯示序號更難查。
    /// </summary>
    public static string Of(IReadOnlyList<string>? labels, int channel)
    {
        if (labels is not null && (uint)channel < (uint)labels.Count)
        {
            var name = labels[channel];
            if (!string.IsNullOrWhiteSpace(name))
            {
                return name;
            }
        }

        return $"#{channel}";
    }
}
