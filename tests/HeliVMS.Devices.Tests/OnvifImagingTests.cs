using System.Net;
using System.Xml.Linq;
using HeliVMS.Devices.Onvif;

namespace HeliVMS.Devices.Tests;

/// <summary>
/// §45 ONVIF Imaging（影像調整）SOAP 組裝與解析：token 是影像來源 token、
/// 只送有值的欄位（null＝不改）、相容 ImagingSettings20 與舊版 ImagingSettings。
/// </summary>
public class OnvifImagingTests
{
    private static readonly XNamespace Img = OnvifImagingXml.Imaging;

    [Fact]
    public void 讀取請求帶影像來源token()
    {
        var xml = OnvifImagingXml.BuildGetSettings("src-1");

        Assert.Equal(Img + "GetImagingSettings", xml.Name);
        Assert.Equal("src-1", xml.Element(Img + "VideoSourceToken")?.Value);
        Assert.Throws<ArgumentException>(() => OnvifImagingXml.BuildGetSettings("  "));
    }

    [Fact]
    public void 寫入請求只放有值的欄位且用不變文化格式()
    {
        var xml = OnvifImagingXml.BuildSetSettings(
            "src-1",
            new OnvifImagingSettings(Brightness: 42.5, Contrast: null, ColorSaturation: 0.75, Sharpness: null));

        Assert.Equal(Img + "SetImagingSettings", xml.Name);
        Assert.Equal("src-1", xml.Element(Img + "VideoSourceToken")?.Value);

        var settings = xml.Element(Img + "ImagingSettings20");
        Assert.NotNull(settings);
        Assert.Equal("42.5", settings!.Element(Img + "Brightness")?.Value);
        Assert.Equal("0.75", settings.Element(Img + "ColorSaturation")?.Value);
        Assert.Null(settings.Element(Img + "Contrast"));
        Assert.Null(settings.Element(Img + "Sharpness"));
    }

    [Fact]
    public void 回應解析相容兩種命名空間且缺欄位回null()
    {
        var modern = XElement.Parse(
            "<s:Body xmlns:s=\"http://www.w3.org/2003/05/soap-envelope\">" +
            "<t:GetImagingSettingsResponse xmlns:t=\"http://www.onvif.org/ver20/imaging/wsdl\">" +
            "<t:ImagingSettings20><t:Brightness>40</t:Brightness><t:Contrast>12.5</t:Contrast>" +
            "<t:ColorSaturation>0.6</t:ColorSaturation><t:Sharpness>3</t:Sharpness>" +
            "</t:ImagingSettings20></t:GetImagingSettingsResponse></s:Body>");

        var parsed = OnvifImagingXml.ParseSettings(modern);
        Assert.Equal(40, parsed.Brightness);
        Assert.Equal(12.5, parsed.Contrast);
        Assert.Equal(0.6, parsed.ColorSaturation);
        Assert.Equal(3, parsed.Sharpness);

        var legacy = XElement.Parse(
            "<s:Body xmlns:s=\"http://www.w3.org/2003/05/soap-envelope\">" +
            "<t:GetImagingSettingsResponse xmlns:t=\"http://www.onvif.org/ver10/imaging/wsdl\">" +
            "<t:ImagingSettings><t:Brightness>55</t:Brightness></t:ImagingSettings>" +
            "</t:GetImagingSettingsResponse></s:Body>");

        var legacyParsed = OnvifImagingXml.ParseSettings(legacy);
        Assert.Equal(55, legacyParsed.Brightness);
        Assert.Null(legacyParsed.Contrast);
        Assert.Null(legacyParsed.ColorSaturation);
        Assert.Null(legacyParsed.Sharpness);

        var empty = OnvifImagingXml.ParseSettings(XElement.Parse("<Body/>"));
        Assert.Null(empty.Brightness);
    }

    [Fact]
    public void 白平衡模式與增益可寫入並解析()
    {
        var xml = OnvifImagingXml.BuildSetSettings(
            "src-1",
            new OnvifImagingSettings(WhiteBalanceMode: "manual", CrGain: 1.5, CbGain: null));

        var wb = xml.Element(Img + "ImagingSettings20")!.Element(Img + "WhiteBalance");
        Assert.NotNull(wb);
        Assert.Equal("Manual", wb!.Element(Img + "Mode")?.Value);
        Assert.Equal("1.5", wb.Element(Img + "CrGain")?.Value);
        Assert.Null(wb.Element(Img + "CbGain"));

        // 沒指定白平衡時不應出現 WhiteBalance 元素。
        var plain = OnvifImagingXml.BuildSetSettings("src-1", new OnvifImagingSettings(Brightness: 10));
        Assert.Null(plain.Element(Img + "ImagingSettings20")!.Element(Img + "WhiteBalance"));

        // 解析：標準 CrGain／CbGain 與別名 RGain／BGain 都認；未知模式回 null。
        var body = XElement.Parse(
            "<s:Body xmlns:s=\"http://www.w3.org/2003/05/soap-envelope\">" +
            "<t:GetImagingSettingsResponse xmlns:t=\"http://www.onvif.org/ver20/imaging/wsdl\">" +
            "<t:ImagingSettings20><t:WhiteBalance><t:Mode>Auto</t:Mode>" +
            "<t:CrGain>1.25</t:CrGain><t:CbGain>1.75</t:CbGain></t:WhiteBalance>" +
            "</t:ImagingSettings20></t:GetImagingSettingsResponse></s:Body>");
        var parsed = OnvifImagingXml.ParseSettings(body);
        Assert.Equal("Auto", parsed.WhiteBalanceMode);
        Assert.Equal(1.25, parsed.CrGain);
        Assert.Equal(1.75, parsed.CbGain);

        var alias = XElement.Parse(
            "<t:ImagingSettings xmlns:t=\"http://www.onvif.org/ver10/imaging/wsdl\">" +
            "<t:WhiteBalance><t:Mode>Weird</t:Mode><t:RGain>2</t:RGain><t:BGain>3</t:BGain></t:WhiteBalance>" +
            "</t:ImagingSettings>");
        var aliasParsed = OnvifImagingXml.ParseSettings(alias);
        Assert.Null(aliasParsed.WhiteBalanceMode);
        Assert.Equal(2, aliasParsed.CrGain);
        Assert.Equal(3, aliasParsed.CbGain);
    }

    [Fact]
    public void 寬動態與日夜切換可寫入並解析()
    {
        var xml = OnvifImagingXml.BuildSetSettings(
            "src-1",
            new OnvifImagingSettings(
                WideDynamicRangeMode: "on",
                WideDynamicRangeLevel: 60,
                IrCutFilter: "auto"));

        var inner = xml.Element(Img + "ImagingSettings20")!;
        var wdr = inner.Element(Img + "WideDynamicRange");
        Assert.NotNull(wdr);
        Assert.Equal("ON", wdr!.Element(Img + "Mode")?.Value);
        Assert.Equal("60", wdr.Element(Img + "Level")?.Value);
        Assert.Equal("AUTO", inner.Element(Img + "IrCutFilter")?.Value);

        // 只給等級時仍產生 WDR 元素但不寫 Mode；沒指定時兩個元素都不出現。
        var levelOnly = OnvifImagingXml.BuildSetSettings(
            "src-1",
            new OnvifImagingSettings(WideDynamicRangeLevel: 25));
        var levelOnlyWdr = levelOnly.Element(Img + "ImagingSettings20")!.Element(Img + "WideDynamicRange");
        Assert.NotNull(levelOnlyWdr);
        Assert.Null(levelOnlyWdr!.Element(Img + "Mode"));
        Assert.Equal("25", levelOnlyWdr.Element(Img + "Level")?.Value);

        var plain = OnvifImagingXml.BuildSetSettings("src-1", new OnvifImagingSettings(Brightness: 10));
        var plainInner = plain.Element(Img + "ImagingSettings20")!;
        Assert.Null(plainInner.Element(Img + "WideDynamicRange"));
        Assert.Null(plainInner.Element(Img + "IrCutFilter"));

        // 解析：WDR Mode／Level 與 IrCutFilter（大小寫正規化）；不認的值回 null。
        var body = XElement.Parse(
            "<t:ImagingSettings xmlns:t=\"http://www.onvif.org/ver10/imaging/wsdl\">" +
            "<t:WideDynamicRange><t:Mode>off</t:Mode><t:Level>75</t:Level></t:WideDynamicRange>" +
            "<t:IrCutFilter>auto</t:IrCutFilter></t:ImagingSettings>");
        var parsed = OnvifImagingXml.ParseSettings(body);
        Assert.Equal("OFF", parsed.WideDynamicRangeMode);
        Assert.Equal(75, parsed.WideDynamicRangeLevel);
        Assert.Equal("AUTO", parsed.IrCutFilter);

        Assert.Null(OnvifImagingXml.NormalizeOnOff("dim"));
        Assert.Null(OnvifImagingXml.NormalizeIrCutFilter("maybe"));
    }

    [Fact]
    public void 讀取可調範圍請求與解析()
    {
        var req = OnvifImagingXml.BuildGetOptions("src-1");
        Assert.Equal(Img + "GetOptions", req.Name);
        Assert.Equal("src-1", req.Element(Img + "VideoSourceToken")?.Value);

        var body = XElement.Parse(
            "<t:ImagingOptions20 xmlns:t=\"http://www.onvif.org/ver20/imaging/wsdl\">" +
            "<t:Brightness><t:Min>0</t:Min><t:Max>100</t:Max></t:Brightness>" +
            "<t:Contrast><t:Min>0</t:Min><t:Max>128</t:Max></t:Contrast>" +
            "<t:ColorSaturation><t:Min>0</t:Min><t:Max>128</t:Max></t:ColorSaturation>" +
            "<t:Sharpness><t:Min>0</t:Min><t:Max>128</t:Max></t:Sharpness>" +
            "<t:WideDynamicRange><t:Level><t:Min>0</t:Min><t:Max>100</t:Max></t:Level></t:WideDynamicRange>" +
            "<t:IrCutFilterModes>ON</t:IrCutFilterModes>" +
            "<t:IrCutFilterModes>auto</t:IrCutFilterModes>" +
            "<t:IrCutFilterModes>OFF</t:IrCutFilterModes>" +
            "</t:ImagingOptions20>");
        var opt = OnvifImagingXml.ParseOptions(body);
        Assert.Equal(0, opt.Brightness!.Min);
        Assert.Equal(100, opt.Brightness.Max);
        Assert.Equal(128, opt.Contrast!.Max);
        Assert.Equal(0, opt.ColorSaturation!.Min);
        Assert.Equal(128, opt.Sharpness!.Max);
        Assert.Equal(100, opt.WideDynamicRangeLevel!.Max);
        Assert.Equal(["ON", "AUTO", "OFF"], opt.IrCutFilterModes);

        // 空回應：全部 null，不猜測。
        var empty = OnvifImagingXml.ParseOptions(XElement.Parse("<Body/>"));
        Assert.Null(empty.Brightness);
        Assert.Null(empty.IrCutFilterModes);
        Assert.Null(empty.WideDynamicRangeLevel);
    }

    [Fact]
    public async Task 能力診斷回報Imaging端點()
    {
        var handler = new ScriptedHandler((_, body) =>
        {
            if (body.Contains("GetCapabilities", StringComparison.Ordinal))
            {
                return OnvifTestHttp.Soap(OnvifTestHttp.Capabilities(
                    ("Imaging", "http://10.20.30.40/onvif/imaging")));
            }

            return OnvifTestHttp.Status(HttpStatusCode.BadRequest, "unexpected");
        });

        using var service = new OnvifDeviceService(
            "http://10.20.30.40/onvif/device_service", "admin", "secret", handler);
        var diag = await service.ProbeCapabilityDiagnosticsAsync();

        Assert.True(diag.HasImaging);
        Assert.Equal("http://10.20.30.40/onvif/imaging", diag.ImagingXAddr);
        Assert.Null(diag.ImagingProbeError);
    }
}
