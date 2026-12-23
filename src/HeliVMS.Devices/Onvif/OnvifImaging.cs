using System.Globalization;
using System.Xml.Linq;

namespace HeliVMS.Devices.Onvif;

/// <summary>ONVIF Imaging 可調整的影像參數（§45）：只帶有值的欄位，<c>null</c>＝不改。</summary>
public sealed record OnvifImagingSettings(
    double? Brightness = null,
    double? Contrast = null,
    double? ColorSaturation = null,
    double? Sharpness = null);

/// <summary>
/// ONVIF Imaging（ver20）SOAP 請求組裝與回應解析（純函式，行為測試在 Devices.Tests）。
/// </summary>
/// <remarks>
/// 影像調整的 token 是<b>影像來源</b> token（<c>VideoSourceToken</c>，取自 profile 的
/// <c>VideoSourceConfiguration/SourceToken</c>），不是 profile token——帶錯會回 ter:InvalidArg。
/// 設定元素同時相容 <c>ImagingSettings20</c>（ver20 標準）與舊版 <c>ImagingSettings</c>。
/// </remarks>
public static class OnvifImagingXml
{
    public static readonly XNamespace Imaging = "http://www.onvif.org/ver20/imaging/wsdl";

    /// <summary>GetImagingSettings 請求。</summary>
    public static XElement BuildGetSettings(string videoSourceToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(videoSourceToken);
        return new XElement(
            Imaging + "GetImagingSettings",
            new XElement(Imaging + "VideoSourceToken", videoSourceToken));
    }

    /// <summary>SetImagingSettings 請求：只放有值的欄位（<c>null</c> 不改）。</summary>
    public static XElement BuildSetSettings(string videoSourceToken, OnvifImagingSettings settings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(videoSourceToken);
        ArgumentNullException.ThrowIfNull(settings);

        var inner = new XElement(Imaging + "ImagingSettings20");
        Add(inner, "Brightness", settings.Brightness);
        Add(inner, "ColorSaturation", settings.ColorSaturation);
        Add(inner, "Contrast", settings.Contrast);
        Add(inner, "Sharpness", settings.Sharpness);

        return new XElement(
            Imaging + "SetImagingSettings",
            new XElement(Imaging + "VideoSourceToken", videoSourceToken),
            inner);
    }

    /// <summary>解析 GetImagingSettings 回應（相容 ImagingSettings20 與舊版 ImagingSettings）。</summary>
    public static OnvifImagingSettings ParseSettings(XElement body)
    {
        ArgumentNullException.ThrowIfNull(body);

        var settings = body.Descendants().FirstOrDefault(e =>
            e.Name.LocalName is "ImagingSettings20" or "ImagingSettings");
        if (settings is null)
        {
            return new OnvifImagingSettings();
        }

        return new OnvifImagingSettings(
            ReadDouble(settings, "Brightness"),
            ReadDouble(settings, "Contrast"),
            ReadDouble(settings, "ColorSaturation"),
            ReadDouble(settings, "Sharpness"));
    }

    private static void Add(XElement parent, string name, double? value)
    {
        if (value is { } v)
        {
            parent.Add(new XElement(Imaging + name, v.ToString("0.###", CultureInfo.InvariantCulture)));
        }
    }

    private static double? ReadDouble(XElement parent, string name)
    {
        var text = parent.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value;
        return double.TryParse(text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }
}
