using System.Net;
using HeliVMS.Devices.Onvif;

namespace HeliVMS.Devices.Tests;

/// <summary>
/// §54 Imaging 服務端點行為：真的走 <see cref="OnvifDeviceService"/>（假 HTTP），
/// 確認 GetCapabilities 解析出的 Imaging XAddr、SOAP Action 與影像來源 token 都送到對的地方；
/// 設備沒回報 Imaging 時丟 NotSupported 而不是靜默失敗。
/// </summary>
public class OnvifImagingServiceTests
{
    private const string ImagingXAddr = "http://10.20.30.41/onvif/imaging";
    private const string DeviceXAddr = "http://10.20.30.41/onvif/device_service";

    private static string SettingsResponse(string brightness) => $"""
        <s:Envelope xmlns:s="http://www.w3.org/2003/05/soap-envelope">
          <s:Body>
            <t:GetImagingSettingsResponse xmlns:t="http://www.onvif.org/ver20/imaging/wsdl">
              <t:ImagingSettings20>
                <t:Brightness>{brightness}</t:Brightness>
              </t:ImagingSettings20>
            </t:GetImagingSettingsResponse>
          </s:Body>
        </s:Envelope>
        """;

    private static string OptionsResponse() => """
        <s:Envelope xmlns:s="http://www.w3.org/2003/05/soap-envelope">
          <s:Body>
            <t:GetOptionsResponse xmlns:t="http://www.onvif.org/ver20/imaging/wsdl">
              <t:ImagingOptions20>
                <t:Brightness><t:Min>0</t:Min><t:Max>100</t:Max></t:Brightness>
              </t:ImagingOptions20>
            </t:GetOptionsResponse>
          </s:Body>
        </s:Envelope>
        """;

    private const string EmptyBodyResponse = """
        <s:Envelope xmlns:s="http://www.w3.org/2003/05/soap-envelope">
          <s:Body />
        </s:Envelope>
        """;

    private static ScriptedHandler ImagingHandler() => new((_, body) =>
    {
        if (body.Contains("GetCapabilities", StringComparison.Ordinal))
        {
            return OnvifTestHttp.Soap(OnvifTestHttp.Capabilities(("Imaging", ImagingXAddr)));
        }

        if (body.Contains("GetImagingSettings", StringComparison.Ordinal))
        {
            return OnvifTestHttp.Soap(SettingsResponse("42"));
        }

        if (body.Contains("GetOptions", StringComparison.Ordinal))
        {
            return OnvifTestHttp.Soap(OptionsResponse());
        }

        return OnvifTestHttp.Soap(EmptyBodyResponse);
    });

    [Fact]
    public async Task 讀取影像參數走Imaging端點與正確Action()
    {
        var handler = ImagingHandler();
        using var service = new OnvifDeviceService(DeviceXAddr, "admin", "secret", handler);

        var settings = await service.GetImagingSettingsAsync("src-1");

        Assert.Equal(42, settings.Brightness);
        var request = handler.Requests.Single(r => r.Body.Contains("GetImagingSettings", StringComparison.Ordinal));
        Assert.Equal(ImagingXAddr, request.Url);
        Assert.Contains("http://www.onvif.org/ver20/imaging/wsdl/GetImagingSettings", request.Body);
        Assert.Contains("src-1", request.Body);
    }

    [Fact]
    public async Task 寫入影像參數走Imaging端點且只送有值欄位()
    {
        var handler = ImagingHandler();
        using var service = new OnvifDeviceService(DeviceXAddr, "admin", "secret", handler);

        await service.SetImagingSettingsAsync("src-1", new OnvifImagingSettings(Brightness: 55));

        var request = handler.Requests.Single(r => r.Body.Contains("SetImagingSettings", StringComparison.Ordinal));
        Assert.Equal(ImagingXAddr, request.Url);
        Assert.Contains("http://www.onvif.org/ver20/imaging/wsdl/SetImagingSettings", request.Body);
        Assert.Contains("src-1", request.Body);
        Assert.Contains("55", request.Body);
        Assert.DoesNotContain("Contrast", request.Body);
    }

    [Fact]
    public async Task 讀取可調範圍走Imaging端點()
    {
        var handler = ImagingHandler();
        using var service = new OnvifDeviceService(DeviceXAddr, "admin", "secret", handler);

        var options = await service.GetImagingOptionsAsync("src-1");

        Assert.Equal(0, options.Brightness!.Min);
        Assert.Equal(100, options.Brightness.Max);
        var request = handler.Requests.Single(r => r.Body.Contains("GetOptions", StringComparison.Ordinal));
        Assert.Equal(ImagingXAddr, request.Url);
        Assert.Contains("http://www.onvif.org/ver20/imaging/wsdl/GetOptions", request.Body);
        Assert.Contains("src-1", request.Body);
    }

    [Fact]
    public async Task 設備沒回報Imaging時丟NotSupported()
    {
        const string deviceXAddr = "http://10.20.30.42/onvif/device_service";
        var handler = new ScriptedHandler((_, body) =>
        {
            if (body.Contains("GetCapabilities", StringComparison.Ordinal))
            {
                return OnvifTestHttp.Soap(OnvifTestHttp.Capabilities(("Media", "http://10.20.30.42/onvif/media")));
            }

            if (body.Contains("GetServices", StringComparison.Ordinal))
            {
                return OnvifTestHttp.Status(
                    HttpStatusCode.InternalServerError,
                    OnvifTestHttp.Fault("ter:ActionNotSupported"));
            }

            return OnvifTestHttp.Status(HttpStatusCode.BadRequest, "unexpected");
        });

        using var service = new OnvifDeviceService(deviceXAddr, "admin", "secret", handler);

        var ex = await Assert.ThrowsAsync<OnvifException>(() => service.GetImagingSettingsAsync("src-1"));
        Assert.Equal(OnvifErrorCode.NotSupported, ex.Code);
        Assert.False(service.HasImaging);
    }
}
