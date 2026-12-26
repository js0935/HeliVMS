using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>一次刷卡事件連動的結果（§157）：綁定的頻道、是否觸發事件錄影、截圖路徑、書籤 Id。</summary>
public sealed record AccessDoorEventLinkResult(
    int ChannelId,
    bool RecordingTriggered,
    string? SnapshotPath,
    long? BookmarkId)
{
    /// <summary>門沒有綁定攝影機頻道（或頻道無效）時不做任何事。</summary>
    public static AccessDoorEventLinkResult None { get; } = new(0, false, null, null);

    /// <summary>是否真的有連動到一個攝影機頻道。</summary>
    public bool Linked => ChannelId > 0;
}

/// <summary>
/// 刷卡事件 → 攝影機連動（§157）：門在 <c>access_doors.camera_channel_id</c> 綁定了頻道時，
/// 事件新增後做三件事——觸發該頻道的事件錄影（沿用 <c>RecordingScheduler.RegisterEvent</c>）、
/// 取該頻道最後影格截圖（<see cref="AccessEventSnapshotWriter"/>）、在回放時間軸加一個書籤
/// （<c>BookmarkRepository</c>，操作者用時間軸就能跳到事件當下）。
/// <para>
/// 三個副作用都以委派注入，這裡只負責「有綁才做、沒綁不做」與固定順序，因此可在測試裡逐項驗證；
/// 任何一個副作用失敗都不該讓刷卡事件本身失敗（呼叫端負責吞例外）。
/// </para>
/// </summary>
public sealed class AccessDoorEventLinker
{
    private readonly Action<int>? _triggerRecording;
    private readonly Func<int, string?>? _captureSnapshot;
    private readonly Func<int, DateTime, string, long?>? _addBookmark;

    /// <param name="triggerRecording">觸發某頻道的事件錄影（Event 模式頻道）。</param>
    /// <param name="captureSnapshot">取某頻道當下影格寫檔，回傳路徑（無影格回 null）。</param>
    /// <param name="addBookmark">在頻道時間軸的 <paramref name="captureSnapshot"/> 時刻加書籤，回傳書籤 Id。</param>
    public AccessDoorEventLinker(
        Action<int>? triggerRecording = null,
        Func<int, string?>? captureSnapshot = null,
        Func<int, DateTime, string, long?>? addBookmark = null)
    {
        _triggerRecording = triggerRecording;
        _captureSnapshot = captureSnapshot;
        _addBookmark = addBookmark;
    }

    /// <summary>依門綁定的攝影機頻道連動；<paramref name="cameraChannelId"/> 為 null／非正數時什麼都不做。</summary>
    public AccessDoorEventLinkResult Link(DoorEvent doorEvent, int? cameraChannelId)
    {
        ArgumentNullException.ThrowIfNull(doorEvent);
        if (cameraChannelId is not { } channelId || channelId <= 0)
        {
            return AccessDoorEventLinkResult.None;
        }

        var recording = false;
        if (_triggerRecording is not null)
        {
            _triggerRecording(channelId);
            recording = true;
        }

        var snapshot = _captureSnapshot?.Invoke(channelId);
        var bookmark = _addBookmark?.Invoke(channelId, doorEvent.OccurredAtUtc, BuildNote(doorEvent));
        return new AccessDoorEventLinkResult(channelId, recording, snapshot, bookmark);
    }

    /// <summary>書籤備註（固定格式，含卡號／方向／結果／原因，時間軸上不用再點進事件就看得出發生什麼）。</summary>
    public static string BuildNote(DoorEvent doorEvent)
    {
        ArgumentNullException.ThrowIfNull(doorEvent);
        var verdict = doorEvent.Granted ? "放行" : "拒絕";
        return $"門禁刷卡：卡號 {doorEvent.CardId} {doorEvent.Direction} {verdict}（{doorEvent.Reason}）";
    }
}
