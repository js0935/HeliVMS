using HeliVMS.Qctek.Nemo;

namespace HeliVMS.Qctek.Tests;

/// <summary>
/// 「這一條請求是不是 QCTek 裝置探測」（<see cref="QctekHttpResponder.IsProbeRequest"/>，§235）。
///
/// <para>
/// 這個判斷決定 Web 中介層要不要把請求轉給 QCTek 相容回應：漏判＝QCC 加裝置時回「無法確認型號」；
/// 誤判＝HeliVMS 自己的 SPA 與 API 被吃掉（瀏覽器開首頁就看不到介面）。
/// 兩個特徵：①裝置資訊路徑（無條件）；②<c>GET /</c> ＋ <c>Authorization: Basic</c>（QCC 專屬）。
/// </para>
/// </summary>
public class QctekHttpProbeTests
{
    [Theory]
    [InlineData("/DVR_Info.htm")]
    [InlineData("/dvr_info.htm")]
    [InlineData("/getparam.cgi?RemoteConsolePort")]
    [InlineData("/GETPARAM.CGI?x=1")]
    [InlineData("/emap/EmapInfo.txt")]
    [InlineData("/emap/emapinfo.txt")]
    public void 裝置資訊路徑不分大小寫都算探測(string path)
    {
        Assert.True(QctekHttpResponder.IsProbeRequest("GET", path, null));
        Assert.True(QctekHttpResponder.IsProbeRequest("get", path, null));
    }

    [Fact]
    public void 帶Basic授權的根路徑才算探測()
    {
        Assert.True(QctekHttpResponder.IsProbeRequest("GET", "/", "Basic YWRtaW46YWRtaW4="));
        Assert.True(QctekHttpResponder.IsProbeRequest("GET", "/", "basic YWRtaW46YWRtaW4="));
        Assert.False(QctekHttpResponder.IsProbeRequest("GET", "/", null));
        Assert.False(QctekHttpResponder.IsProbeRequest("GET", "/", "Bearer abc"));
        Assert.False(QctekHttpResponder.IsProbeRequest("GET", "/", "Basic"));
    }

    [Fact]
    public void 非GET或一般路徑都不算探測()
    {
        Assert.False(QctekHttpResponder.IsProbeRequest("POST", "/DVR_Info.htm", null));
        Assert.False(QctekHttpResponder.IsProbeRequest("HEAD", "/getparam.cgi", null));
        Assert.False(QctekHttpResponder.IsProbeRequest("GET", "/api/channels", "Basic YWRtaW46YWRtaW4="));
        Assert.False(QctekHttpResponder.IsProbeRequest("GET", "/index.html", null));
    }
}
