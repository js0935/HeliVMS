using HeliVMS.Shared.Models;

namespace HeliVMS.Alarms;

/// <summary>
/// 事件規則層級截圖（QCV8001 Action 索引 10）：規則命中時把該頻道當下的影格寫成一張 BMP。
/// </summary>
/// <remarks>
/// 檔名固定 <c>rule-&lt;ruleId&gt;-ch&lt;channel&gt;-&lt;yyyyMMdd-HHmmss&gt;.bmp</c>：與事件自帶的
/// <c>motion-…</c>／<c>ai-…</c>／<c>tamper-…</c> 快照分開，操作員一眼看得出這張是誰留的。
/// 沒有影格（頻道不在牆上、剛連線）時回 null——不寫空圖，也不讓規則因為截圖失敗而中斷通知。
/// </remarks>
public static class RuleSnapshotWriter
{
    public static string? TrySave(VideoFrame? frame, string snapshotDir, int ruleId, int channelId, DateTime localNow)
    {
        if (frame is null || frame.Width <= 0 || frame.Height <= 0)
        {
            return null;
        }

        if (frame.Pixels.Length < frame.Width * frame.Height * 3)
        {
            return null;
        }

        try
        {
            Directory.CreateDirectory(snapshotDir);
            var path = Path.Combine(
                snapshotDir,
                string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "rule-{0}-ch{1:000}-{2:yyyyMMdd-HHmmss}.bmp",
                    ruleId,
                    channelId,
                    localNow));
            BmpSnapshotWriter.Save(frame, path);
            return path;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}
