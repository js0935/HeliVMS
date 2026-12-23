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
}
