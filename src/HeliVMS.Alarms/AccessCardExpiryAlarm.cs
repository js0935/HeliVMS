using System.Text;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>
/// 卡片到期提醒轉成事件中心事件（§165）：即將到期與已過期。
/// <para>
/// 事件沒有對應的攝影機頻道（<see cref="AlarmEventRecord.ChannelId"/>＝0，資料庫 <c>channel_id</c> 為 NULL），
/// 走事件中心的系統事件路徑；事件類型各自獨立讓篩選看得出來源。
/// </para>
/// </summary>
public static class AccessCardExpiryAlarm
{
    /// <summary>卡片即將到期。</summary>
    public const string Expiring = EventTaxonomy.AccessCardExpiring;

    /// <summary>卡片已過期。</summary>
    public const string Expired = EventTaxonomy.AccessCardExpired;

    /// <summary>依到期狀態挑事件類型。</summary>
    public static string EventType(AccessCardExpiryState state) =>
        state == AccessCardExpiryState.Expired ? Expired : Expiring;

    /// <summary>
    /// 組一筆事件記錄。明細是固定格式（測試與外部接收端可辨識）：
    /// <c>kind=card;id=N;cardNo=…;name=…;state=expired|expiring;validTo=…;days=N;warnDays=N</c>。
    /// </summary>
    public static AlarmEventRecord Build(
        AccessCard card,
        AccessCardExpiryState state,
        DateTime atUtc,
        int warnDays,
        int? daysLeft = null,
        long id = 0)
    {
        var detail = new StringBuilder()
            .Append("kind=card")
            .Append(";id=").Append(card.Id)
            .Append(";cardNo=").Append(card.CardNo)
            .Append(";name=").Append(card.Name)
            .Append(";state=").Append(state == AccessCardExpiryState.Expired ? "expired" : "expiring")
            .Append(";validTo=").Append(card.ValidToUtc is { } to ? SqliteStore.Iso(to) : "-")
            .Append(";days=").Append(daysLeft ?? 0)
            .Append(";warnDays=").Append(warnDays)
            .ToString();

        return new AlarmEventRecord
        {
            Id = id,
            ChannelId = 0,
            EventType = EventType(state),
            StartUtc = atUtc,
            Detail = detail,
        };
    }
}
