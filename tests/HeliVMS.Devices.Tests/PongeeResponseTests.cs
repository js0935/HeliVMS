using HeliVMS.Devices.Pongee;

namespace HeliVMS.Devices.Tests;

/// <summary>
/// Pongee 回應解析（<c>T&lt;cc&gt;AA&lt;CR&gt;&lt;LF&gt;</c>）。
/// 只有 <c>04</c>（無資料）與 <c>06</c>（成功）是文件確認的；其他狀態字元必須落 Unknown，
/// 否則「開門失敗」會被當成「開門成功」——這是這一段最容易靜默出錯的地方。
/// </summary>
public class PongeeResponseTests
{
    [Fact]
    public void 無資料回應解析為NoData()
    {
        var response = PongeeResponse.TryParse("T\u000400");

        Assert.NotNull(response);
        Assert.Equal(PongeeResponseKind.NoData, response!.Kind);
        Assert.Equal(0, response.Address);
        Assert.Equal('\u0004', response.StatusChar);
    }

    [Fact]
    public void 開門成功回應解析為Ack()
    {
        var response = PongeeResponse.TryParse("T\u000612");

        Assert.NotNull(response);
        Assert.Equal(PongeeResponseKind.Ack, response!.Kind);
        Assert.Equal(12, response.Address);
    }

    [Fact]
    public void 未知狀態字元保留原字元不誤判成功()
    {
        var response = PongeeResponse.TryParse("T\u000712");

        Assert.NotNull(response);
        Assert.Equal(PongeeResponseKind.Unknown, response!.Kind);
        Assert.Equal('\u0007', response.StatusChar);
        Assert.NotEqual(PongeeResponseKind.Ack, response.Kind);
    }

    [Fact]
    public void 刷卡記錄解析為Record並保留原始文字()
    {
        const string raw = "0100123456ABCD";

        var response = PongeeResponse.TryParse(raw);

        Assert.NotNull(response);
        Assert.Equal(PongeeResponseKind.Record, response!.Kind);
        Assert.Equal(raw, response.Raw);
    }

    [Fact]
    public void 空字串不會解析出回應()
    {
        Assert.Null(PongeeResponse.TryParse(""));
        Assert.Null(PongeeResponse.TryParse(null));
    }
}
