using System.Text;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>
/// 門禁心跳轉成事件中心事件（§155）：控制器與刷卡機的離線／恢復。
/// <para>
/// 事件沒有對應的攝影機頻道（<see cref="AlarmEventRecord.ChannelId"/>＝0，資料庫 <c>channel_id</c> 為 NULL，
/// schema v67 起可空），所以走事件中心的系統事件路徑，事件類型各自獨立讓篩選看得出來源。
/// </para>
/// </summary>
public static class AccessHeartbeatAlarm
{
    /// <summary>控制器離線。</summary>
    public const string DeviceOffline = EventTaxonomy.AccessDeviceOffline;

    /// <summary>控制器恢復。</summary>
    public const string DeviceOnline = EventTaxonomy.AccessDeviceOnline;

    /// <summary>刷卡機離線。</summary>
    public const string DoorOffline = EventTaxonomy.AccessDoorOffline;

    /// <summary>刷卡機恢復。</summary>
    public const string DoorOnline = EventTaxonomy.AccessDoorOnline;

    /// <summary>依對象種類與在線與否挑事件類型。</summary>
    public static string EventType(AccessHeartbeatKind kind, bool online) => kind == AccessHeartbeatKind.Device
        ? (online ? DeviceOnline : DeviceOffline)
        : (online ? DoorOnline : DoorOffline);

    /// <summary>
    /// 組一筆事件記錄。明細是固定格式（測試與外部接收端可辨識）：
    /// <c>kind=device|door;id=N;name=…;state=offline|online[;error=…]</c>。
    /// </summary>
    public static AlarmEventRecord Build(
        AccessHeartbeatKind kind,
        long targetId,
        bool online,
        string name,
        DateTime atUtc,
        string? error = null,
        long id = 0)
    {
        var detail = new StringBuilder()
            .Append("kind=").Append(kind == AccessHeartbeatKind.Device ? "device" : "door")
            .Append(";id=").Append(targetId)
            .Append(";name=").Append(name)
            .Append(";state=").Append(online ? "online" : "offline");
        if (!online && !string.IsNullOrWhiteSpace(error))
        {
            detail.Append(";error=").Append(error.Trim());
        }

        return new AlarmEventRecord
        {
            Id = id,
            ChannelId = 0,
            EventType = EventType(kind, online),
            StartUtc = atUtc,
            Detail = detail.ToString(),
        };
    }
}
