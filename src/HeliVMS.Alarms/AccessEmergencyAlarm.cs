using System.Text;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>
/// 消防／緊急全開的事件中心事件（§167）：觸發（<c>access_emergency_release</c>）與解除（<c>access_emergency_clear</c>）。
/// 事件沒有對應的攝影機頻道（<see cref="AlarmEventRecord.ChannelId"/>＝0，資料庫 <c>channel_id</c> 為 NULL）。
/// </summary>
public static class AccessEmergencyAlarm
{
    /// <summary>緊急全開觸發。</summary>
    public const string Release = EventTaxonomy.AccessEmergencyRelease;

    /// <summary>緊急全開解除。</summary>
    public const string Clear = EventTaxonomy.AccessEmergencyClear;

    /// <summary>組觸發事件：明細 <c>kind=emergency;releaseId=N;scope=all|group;group=…;doors=N;opened=M;failed=K;source=…</c>。</summary>
    public static AlarmEventRecord BuildRelease(
        long releaseId,
        string scope,
        long? groupId,
        int doors,
        int opened,
        int failed,
        string source,
        DateTime atUtc,
        long id = 0)
    {
        var detail = new StringBuilder()
            .Append("kind=emergency")
            .Append(";releaseId=").Append(releaseId)
            .Append(";scope=").Append(scope)
            .Append(";group=").Append(groupId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-")
            .Append(";doors=").Append(doors)
            .Append(";opened=").Append(opened)
            .Append(";failed=").Append(failed)
            .Append(";source=").Append(source)
            .ToString();
        return new AlarmEventRecord
        {
            Id = id,
            ChannelId = 0,
            EventType = Release,
            StartUtc = atUtc,
            Detail = detail,
        };
    }

    /// <summary>組解除事件：明細 <c>kind=emergency;released=N;source=…</c>。</summary>
    public static AlarmEventRecord BuildClear(int released, string source, DateTime atUtc, long id = 0)
    {
        var detail = new StringBuilder()
            .Append("kind=emergency")
            .Append(";released=").Append(released)
            .Append(";source=").Append(source)
            .ToString();
        return new AlarmEventRecord
        {
            Id = id,
            ChannelId = 0,
            EventType = Clear,
            StartUtc = atUtc,
            Detail = detail,
        };
    }
}
