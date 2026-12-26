using HeliVMS.Shared.Models;

namespace HeliVMS.Alarms;

/// <summary>
/// 刷卡事件連動截圖（§157）：門綁定了攝影機頻道時，刷卡事件當下取該頻道最後一張影格寫成 BMP。
/// </summary>
/// <remarks>
/// 檔名固定 <c>access-door-&lt;doorId&gt;-ch&lt;channel&gt;-&lt;yyyyMMdd-HHmmss&gt;.bmp</c>：與事件自帶的
/// <c>motion-…</c>／<c>ai-…</c> 與規則的 <c>rule-…</c> 分開，操作員一眼看得出這張是誰留的。
/// 沒有影格（頻道不在牆上、剛連線）時回 null——不寫空圖，也不讓截圖失敗中斷錄影觸發與書籤。
/// </remarks>
public static class AccessEventSnapshotWriter
{
    public static string? TrySave(VideoFrame? frame, string snapshotDir, long doorId, int channelId, DateTime localNow)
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
                    "access-door-{0}-ch{1:000}-{2:yyyyMMdd-HHmmss}.bmp",
                    doorId,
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
