using System.Net;
using System.Text;
using HeliVMS.Devices.Onvif;
using HeliVMS.Devices.Ptz;

namespace HeliVMS.Devices.Tests;

[Collection(OnvifPtzCacheCollection.Name)]
public class OnvifPtzExecutorTests
{
    private const string Cap = @"{0}<d:GetCapabilitiesResponse xmlns:d=""http://www.onvif.org/ver10/device/wsdl""><d:Capabilities><d:PTZ><d:XAddr>http://dev/ptz</d:XAddr></d:PTZ></d:Capabilities></d:GetCapabilitiesResponse>{1}";
    private const string EnvOpen = @"<?xml version=""1.0""?><s:Envelope xmlns:s=""http://www.w3.org/2003/05/soap-envelope""><s:Body>";
    private const string EnvClose = "</s:Body></s:Envelope>";

    private sealed class Handler : HttpMessageHandler
    {
        public Func<string, string, string> Resolve { get; set; } = static (_, _) => string.Empty;
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            Bodies.Add(body);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(Resolve(request.RequestUri!.ToString(), body), Encoding.UTF8, "application/soap+xml"),
            };
        }
    }

    private static string PresetsXml(string inner) => EnvOpen + inner + EnvClose;

    private static string PresetBody(params (string Token, string Name)[] presets)
    {
        var xml = "<tptz:GetPresetsResponse xmlns:tptz=\"http://www.onvif.org/ver20/ptz/wsdl\" " +
                  "xmlns:tt=\"http://www.onvif.org/ver10/schema\">";
        foreach (var (t, n) in presets)
        {
            xml += $"<tptz:Preset token=\"{t}\"><tt:Name>{n}</tt:Name></tptz:Preset>";
        }

        xml += "</tptz:GetPresetsResponse>";
        return xml;
    }

    private static async Task<(OnvifPtzExecutor Executor, OnvifDeviceService Device)> MakeAsync(
        Handler handler,
        params (string Token, string Name)[] presets)
    {
        handler.Resolve = (_, body) =>
        {
            if (body.Contains("GetCapabilities"))
            {
                return EnvOpen + string.Format(Cap, string.Empty, string.Empty) + EnvClose;
            }

            if (body.Contains("GetPresets"))
            {
                return PresetsXml(PresetBody(presets));
            }

            if (body.Contains("GotoPreset"))
            {
                return EnvOpen + "<tptz:GotoPresetResponse xmlns:tptz=\"http://www.onvif.org/ver20/ptz/wsdl\" />" + EnvClose;
            }

            return EnvOpen + EnvClose;
        };
        var device = new OnvifDeviceService("http://dev/devicemgmt", null, null, handler);
        return (new OnvifPtzExecutor(device, "prof1"), device);
    }

    [Fact]
    public async Task GotoPreset_ResolvesNameToToken_AndCallsGoto()
    {
        var handler = new Handler();
        var (executor, _) = await MakeAsync(handler, ("tok1", "Entrance"), ("tok2", "Lobby"));

        await executor.GotoPresetAsync("Lobby");

        Assert.Contains(handler.Bodies, b => b.Contains("GotoPreset") && b.Contains("tok2"));
    }

    /// <summary>
    /// 帶 <c>PresetToken</c> 的 SetPreset＝把「那一個」預設點的位置更新成目前位置
    /// （參考機 PTZ 面板的「儲存位置」）；不帶就是新增。<c>PresetToken</c> 是規範裡的選填元素，
    /// 少了它裝置只會再配一個新 Token，而巡邏／圖控指的还是舊位置。
    /// </summary>
    [Fact]
    public async Task SetPreset_WithToken_OverwritesThatPreset()
    {
        var handler = new Handler();
        var (_, device) = await MakeAsync(handler);

        await device.SetPtzPresetAsync("prof1", "Lobby", "tok2");
        await device.SetPtzPresetAsync("prof1", "Lobby");

        var overwrite = Assert.Single(handler.Bodies, b => b.Contains("SetPreset") && b.Contains("tok2"));
        Assert.Contains("SetPreset", overwrite);
        Assert.Contains("Lobby", overwrite);

        // 新增路徑（沒有 Token）不得帶 PresetToken，否則裝置端會去找一個不存在的預設點。
        var create = handler.Bodies.Last(b => b.Contains("SetPreset"));
        Assert.DoesNotContain("PresetToken", create);
    }

    [Fact]
    public async Task GotoPreset_NoPtzCapability_Throws()
    {
        var handler = new Handler();
        handler.Resolve = (_, body) => body.Contains("GetCapabilities")
            ? PresetsXml("<d:GetCapabilitiesResponse xmlns:d=\"http://www.onvif.org/ver10/device/wsdl\"><d:Capabilities /></d:GetCapabilitiesResponse>")
            : EnvOpen + EnvClose;
        using var device = new OnvifDeviceService("http://dev/devicemgmt", null, null, handler);
        var executor = new OnvifPtzExecutor(device, "prof1");

        await Assert.ThrowsAsync<InvalidOperationException>(() => executor.GotoPresetAsync("Lobby"));
    }

    [Fact]
    public async Task GotoPreset_UnknownName_Throws()
    {
        var handler = new Handler();
        var (executor, _) = await MakeAsync(handler, ("tok1", "Entrance"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => executor.GotoPresetAsync("Nope"));
    }

    [Fact]
    public async Task GotoPreset_CachesPresets_OnlyOneGetPresets()
    {
        var handler = new Handler();
        var (executor, _) = await MakeAsync(handler, ("tok1", "Entrance"), ("tok2", "Lobby"));

        await executor.GotoPresetAsync("Entrance");
        await executor.GotoPresetAsync("Lobby");

        Assert.Equal(1, handler.Bodies.Count(b => b.Contains("GetPresets")));
        Assert.Equal(2, handler.Bodies.Count(b => b.Contains("GotoPreset")));
    }

    [Fact]
    public async Task GotoPreset_EmptyPresets_Throws()
    {
        var handler = new Handler();
        var (executor, _) = await MakeAsync(handler);

        await Assert.ThrowsAsync<InvalidOperationException>(() => executor.GotoPresetAsync("Entrance"));
    }

    [Fact]
    public async Task GotoPreset_SendsProfileToken()
    {
        var handler = new Handler();
        var (executor, _) = await MakeAsync(handler, ("tok1", "Entrance"));

        await executor.GotoPresetAsync("Entrance");

        var gotoBody = handler.Bodies.Single(b => b.Contains("GotoPreset"));
        Assert.Contains("prof1", gotoBody);
    }

    [Fact]
    public async Task GotoPreset_MultiPreset_PicksCorrectToken()
    {
        var handler = new Handler();
        var (executor, _) = await MakeAsync(handler, ("tok1", "Entrance"), ("tok2", "Lobby"), ("tok3", "Parking"));

        await executor.GotoPresetAsync("Parking");

        Assert.Contains(handler.Bodies, b => b.Contains("GotoPreset") && b.Contains("tok3"));
        Assert.DoesNotContain(handler.Bodies, b => b.Contains("GotoPreset") && b.Contains("tok1"));
    }

    // ── 軌跡巡航的參數守門（§223）─────────────────────────────────────────────

    /// <summary>
    /// 參數不合法時要在送任何 SOAP 之前就擋下來：一個全 0 的移動向量送出去，
    /// 攝影機的回應是「成功」，但畫面根本沒動——操作員只會以為 PTZ 壞了。
    /// </summary>
    [Fact]
    public async Task 軌跡巡航的移動向量為空時直接拒絕()
    {
        var executor = new OnvifPtzExecutor(
            new OnvifDeviceService("http://127.0.0.1/onvif/device_service"), "prof1");

        var ex = await Assert.ThrowsAsync<ArgumentNullException>(
            () => executor.ContinuousMoveAsync(null!, TimeSpan.FromSeconds(1)));

        Assert.Equal("move", ex.ParamName);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(2, 0, 0)]
    [InlineData(0, -1.5, 0)]
    public async Task 軌跡巡航的移動向量不合法時直接拒絕(double pan, double tilt, double zoom)
    {
        var executor = new OnvifPtzExecutor(
            new OnvifDeviceService("http://127.0.0.1/onvif/device_service"), "prof1");

        var ex = await Assert.ThrowsAsync<ArgumentException>(
            () => executor.ContinuousMoveAsync(new PatrolMove(pan, tilt, zoom), TimeSpan.FromSeconds(1)));

        Assert.Equal("move", ex.ParamName);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task 軌跡巡航的移動秒數不是正數時直接拒絕(double seconds)
    {
        var executor = new OnvifPtzExecutor(
            new OnvifDeviceService("http://127.0.0.1/onvif/device_service"), "prof1");

        var ex = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => executor.ContinuousMoveAsync(new PatrolMove(1, 0, 0), TimeSpan.FromSeconds(seconds)));

        Assert.Equal("duration", ex.ParamName);
    }

}