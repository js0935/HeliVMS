using HeliVMS.Recording.Talk;

namespace HeliVMS.Recording.Tests;

/// <summary>
/// 主機麥克風清單的「拿不到就回空清單」（<see cref="MicrophoneCatalog.List"/>，§226）。
///
/// <para>
/// 裝置清單只能靠 ffmpeg <c>-list_devices</c> 問出來。沒有 ffmpeg（精簡安裝）、
/// 遠端桌面、無麥克風的主機都是常態，這些情況一律回空清單而不是丟例外——
/// 呼叫端要顯示的是「沒有可用麥克風」，不是一個讓對講整頁壞掉的例外。
/// </para>
/// <para>用不存在的執行檔與一個不認得這些參數的系統程式，因此不依賴本機有沒有裝 ffmpeg。</para>
/// </summary>
public sealed class MicrophoneCatalogTests
{
    [Fact]
    public void 執行檔不存在時回空清單而不是丟例外()
    {
        var devices = MicrophoneCatalog.List("helivms-no-such-ffmpeg.exe");

        Assert.Empty(devices);
    }

    /// <summary>
    /// 真的啟動了一個行程、但它的輸出裡沒有「DirectShow audio devices」區段：
    /// 解析結果必須是空清單（不能把不相干的行當成麥克風名稱）。
    /// </summary>
    [Fact]
    public void 外部程式輸出沒有音訊區段時回空清單()
    {
        var system = Environment.SystemDirectory;
        var program = Path.Combine(system, "cmd.exe");
        if (!File.Exists(program))
        {
            return;
        }

        var devices = MicrophoneCatalog.List(program);

        Assert.Empty(devices);
    }

    /// <summary>解析只看「音訊區段之後」的帶引號行：影片裝置與其他區段不能混進麥克風清單。</summary>
    [Fact]
    public void 解析只取音訊區段之後的裝置名稱()
    {
        const string output =
            "[dshow @ 000] \"USB Camera\" (video)\n" +
            "[dshow @ 000] DirectShow video devices (some may be both video and audio devices)\n" +
            "[dshow @ 000]  \"USB Camera\"\n" +
            "[dshow @ 000] DirectShow audio devices\n" +
            "[dshow @ 000]  \"麥克風 (Realtek Audio)\"\n" +
            "[dshow @ 000]  \"立體聲混音 (Realtek Audio)\"\n" +
            "[dshow @ 000]  \"麥克風 (Realtek Audio)\"\n";

        var devices = MicrophoneCatalog.Parse(output);

        Assert.Equal(["麥克風 (Realtek Audio)", "立體聲混音 (Realtek Audio)"], devices);
    }
}
