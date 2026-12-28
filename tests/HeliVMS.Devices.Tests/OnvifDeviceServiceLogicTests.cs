using System.Net;
using System.Xml.Linq;
using HeliVMS.Devices.Onvif;

namespace HeliVMS.Devices.Tests;

/// <summary>
/// OnvifDeviceService 的純邏輯／錯誤分支（§295）：能力診斷快照、UTC 時間解析邊界、
/// HTTP 狀態錯誤訊息，以及無帳號時不採用 HTTP 認證挑戰／不降級明碼。
/// </summary>
public sealed class OnvifDeviceServiceLogicTests
{
    private const string XAddr = "http://192.168.1.5/onvif/device_service";

    [Fact]
    public void 能力診斷快照未探測時各項為null且預設安全模式為Digest()
    {
        using var svc = new OnvifDeviceService(XAddr, "admin", "secret", new ScriptedHandler((_, _) => OnvifTestHttp.Status(HttpStatusCode.InternalServerError)));

        var snapshot = svc.CreateCapabilityDiagnosticsSnapshot();

        Assert.Equal(XAddr, snapshot.DeviceXAddr);
        Assert.Null(snapshot.MediaXAddr);
        Assert.Null(snapshot.PtzXAddr);
        Assert.Null(snapshot.IoXAddr);
        Assert.Null(snapshot.EventXAddr);
        Assert.Null(snapshot.ImagingXAddr);
        Assert.Null(snapshot.HasPtz);
        Assert.Null(snapshot.HasIo);
        Assert.Null(snapshot.HasEvents);
        Assert.Null(snapshot.HasImaging);
        Assert.Equal("PasswordDigest", snapshot.WsSecurityMode);
        Assert.Null(snapshot.HttpAuthScheme);
        Assert.False(snapshot.ClockSkewResolved);
        Assert.Null(snapshot.ClockSkewSeconds);
        Assert.Null(snapshot.PtzProbeError);
        Assert.Null(snapshot.IoProbeError);
        Assert.Null(snapshot.EventProbeError);
        Assert.Null(snapshot.ImagingProbeError);
    }

    [Fact]
    public void UTC時間解析缺欄位或越界或不存在日期回null而秒數六十夾成五十九()
    {
        static XElement Body(string utc) => XElement.Parse($"<Body><UTCDateTime>{utc}</UTCDateTime></Body>");

        Assert.Null(OnvifDeviceService.TryReadUtcDateTime(Body("<Time><Hour>1</Hour><Minute>0</Minute><Second>0</Second></Time>")));
        Assert.Null(OnvifDeviceService.TryReadUtcDateTime(Body(
            "<Date><Year>2026</Year><Month>13</Month><Day>1</Day></Date><Time><Hour>1</Hour><Minute>0</Minute><Second>0</Second></Time>")));
        Assert.Null(OnvifDeviceService.TryReadUtcDateTime(Body(
            "<Date><Year>2026</Year><Month>2</Month><Day>30</Day></Date><Time><Hour>1</Hour><Minute>0</Minute><Second>0</Second></Time>")));
        Assert.Null(OnvifDeviceService.TryReadUtcDateTime(Body(
            "<Date><Year>2026</Year><Month>1</Month><Day>1</Day></Date><Time><Hour>24</Hour><Minute>0</Minute><Second>0</Second></Time>")));

        var clamped = OnvifDeviceService.TryReadUtcDateTime(Body(
            "<Date><Year>2026</Year><Month>1</Month><Day>2</Day></Date><Time><Hour>3</Hour><Minute>4</Minute><Second>60</Second></Time>"));
        Assert.NotNull(clamped);
        Assert.Equal(59, clamped!.Value.Second);
    }

    [Fact]
    public async Task HTTP錯誤狀態轉成對應的錯誤訊息()
    {
        using var notSupported = new OnvifDeviceService(
            XAddr, "admin", "secret", new ScriptedHandler((_, _) => OnvifTestHttp.Status(HttpStatusCode.NotImplemented)));
        var ex1 = await Assert.ThrowsAsync<OnvifException>(() => notSupported.GetInfoAsync());
        Assert.Contains("設備不支援此 ONVIF 操作", ex1.Message);

        using var failed = new OnvifDeviceService(
            XAddr, "admin", "secret", new ScriptedHandler((_, _) => OnvifTestHttp.Status(HttpStatusCode.InternalServerError)));
        var ex2 = await Assert.ThrowsAsync<OnvifException>(() => failed.GetInfoAsync());
        Assert.Contains("ONVIF 請求失敗：HTTP 500", ex2.Message);
    }

    [Fact]
    public async Task 無帳號時不採用HTTP認證挑戰也不降級明碼()
    {
        using var svc = new OnvifDeviceService(
            XAddr,
            username: null,
            password: null,
            new ScriptedHandler((_, _) => OnvifTestHttp.Status(
                HttpStatusCode.Unauthorized,
                wwwAuthenticate: "Digest realm=\"Cam\", nonce=\"abc123\", qop=\"auth\"")));

        await Assert.ThrowsAsync<OnvifException>(() => svc.GetInfoAsync());

        var snapshot = svc.CreateCapabilityDiagnosticsSnapshot();
        Assert.Null(snapshot.HttpAuthScheme);
        Assert.Equal("None", snapshot.WsSecurityMode);
    }
}
