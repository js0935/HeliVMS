using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// §30 遠端節點回放設定：只收 http／https 絕對網址、開關＝1 才算啟用、快取在暫存目錄下。
/// </summary>
public class RemotePlaybackSettingsTests
{
    [Fact]
    public void 只收HTTP與HTTPS的絕對網址()
    {
        Assert.Equal(new Uri("http://192.168.1.20:5080/"), RemotePlaybackSettings.BaseUriOf("http://192.168.1.20:5080"));
        Assert.Equal(new Uri("https://node.local/"), RemotePlaybackSettings.BaseUriOf(" https://node.local "));
        Assert.Null(RemotePlaybackSettings.BaseUriOf(null));
        Assert.Null(RemotePlaybackSettings.BaseUriOf("   "));
        Assert.Null(RemotePlaybackSettings.BaseUriOf("192.168.1.20:5080"));
        Assert.Null(RemotePlaybackSettings.BaseUriOf("ftp://node.local"));
    }

    [Fact]
    public void 開關為1且網址合法才算啟用()
    {
        Assert.True(RemotePlaybackSettings.IsActive("1", "http://node.local:5080"));
        Assert.False(RemotePlaybackSettings.IsActive("0", "http://node.local:5080"));
        Assert.False(RemotePlaybackSettings.IsActive(null, "http://node.local:5080"));
        Assert.False(RemotePlaybackSettings.IsActive("1", "not a url"));
        Assert.False(RemotePlaybackSettings.IsActive("1", null));
    }

    [Fact]
    public void 快取資料夾在暫存目錄下()
    {
        var root = RemotePlaybackSettings.CacheRoot(@"C:\Temp");
        Assert.Equal(Path.Combine(@"C:\Temp", "helivms-remote-playback"), root);
    }
}
