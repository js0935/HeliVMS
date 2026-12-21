namespace HeliVMS.Recording;

using HeliVMS.Shared.Models;

/// <summary>
/// 服務端事件偵測的對象挑選（§29）：Windows 服務（<c>HeliVMS.Agent</c>）接管錄影時，
/// 哪些頻道需要自己解碼跑移動偵測。
/// </summary>
/// <remarks>
/// <para>
/// 只挑 <see cref="RecordingMode.Event"/>：全時／排程／手動模式的頻道不靠事件開錄，
/// 幫它們解碼偵測只是白燒 CPU；Event 模式則相反——沒有事件就永遠不錄。
/// </para>
/// <para>
/// 沒有串流位址（主流與次流都空）或已停用的頻道也排除：前者連不上（解碼只會一直重連），
/// 後者本來就不該有任何動作。
/// </para>
/// </remarks>
public static class EventDetectionPlan
{
    /// <summary>這個頻道要不要在服務端解碼跑偵測。</summary>
    public static bool ShouldWatch(ChannelInfo channel)
    {
        ArgumentNullException.ThrowIfNull(channel);

        if (!channel.Enabled || channel.RecordingMode != RecordingMode.Event)
        {
            return false;
        }

        return !string.IsNullOrWhiteSpace(channel.MainStreamUrl)
            || !string.IsNullOrWhiteSpace(channel.SubStreamUrl);
    }

    /// <summary>需要偵測的頻道清單（保持原順序）。</summary>
    public static IReadOnlyList<ChannelInfo> ChannelsToWatch(IEnumerable<ChannelInfo> channels)
    {
        ArgumentNullException.ThrowIfNull(channels);
        return channels.Where(ShouldWatch).ToList();
    }

    /// <summary>偵測解碼要用哪一個位址：次流優先（成本低），沒有次流才退回主流。</summary>
    public static string? DecodeUrlOf(ChannelInfo channel)
    {
        ArgumentNullException.ThrowIfNull(channel);

        if (!string.IsNullOrWhiteSpace(channel.SubStreamUrl))
        {
            return channel.SubStreamUrl;
        }

        return string.IsNullOrWhiteSpace(channel.MainStreamUrl) ? null : channel.MainStreamUrl;
    }
}
