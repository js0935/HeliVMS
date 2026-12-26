using System.Text;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>
/// 刷卡被拒轉成事件中心事件（§172）：<c>access_denied</c>，沒有對應的攝影機頻道
/// （<see cref="AlarmEventRecord.ChannelId"/>＝0，資料庫 <c>channel_id</c> 為 NULL）。
/// </summary>
public static class AccessDeniedAlarm
{
    /// <summary>事件類型。</summary>
    public const string EventType = EventTaxonomy.AccessDenied;

    /// <summary>
    /// 組一筆事件記錄。明細固定格式：<c>kind=denied;doorId=N;cardId=…;direction=In|Out;reason=…</c>。
    /// </summary>
    public static AlarmEventRecord Build(DoorEvent doorEvent, DateTime atUtc, long id = 0)
    {
        var detail = new StringBuilder()
            .Append("kind=denied")
            .Append(";doorId=").Append(doorEvent.DoorId)
            .Append(";cardId=").Append(doorEvent.CardId)
            .Append(";direction=").Append(doorEvent.Direction)
            .Append(";reason=").Append(doorEvent.Reason)
            .ToString();
        return new AlarmEventRecord
        {
            Id = id,
            ChannelId = 0,
            EventType = EventType,
            StartUtc = atUtc,
            Detail = detail,
        };
    }
}
