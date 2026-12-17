using HeliVMS.Qctek.Live;

namespace HeliVMS.Qctek.Tests;

/// <summary>
/// 測試用回放 pacing：模擬牆鐘由 <see cref="QctekPlaybackPacing.Sleep"/> 直接推進，
/// 所以等待是確定性的零真實延遲。既有行為測試注入它（不讓 1× pacing 拖慢或逾時），
/// pacing 的測試則另外注入可觀察睡眠總量的模擬時鐘。
/// </summary>
internal static class NoWaitPlaybackPacing
{
    /// <summary>預設正式參數（領先 3 秒／上限 5 秒／每 50 ms 輪詢）＋不真正等待的時鐘。</summary>
    public static QctekPlaybackPacing Create()
    {
        var now = new DateTime(2026, 12, 17, 0, 0, 0, DateTimeKind.Utc);
        return new QctekPlaybackPacing
        {
            Clock = () => now,
            Sleep = ms => now = now.AddMilliseconds(ms),
        };
    }
}
