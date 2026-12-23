using System.Globalization;
using System.Xml.Linq;

namespace HeliVMS.Devices.Onvif;

/// <summary>
/// ONVIF Imaging 可調整的影像參數（§45／§46）：只帶有值的欄位，<c>null</c>＝不改。
/// 白平衡（§46）：<see cref="WhiteBalanceMode"/> 為 <c>Auto</c>／<c>Manual</c>，
/// 手動時的增益是 <see cref="CrGain"/>（Cr／R 通道）與 <see cref="CbGain"/>（Cb／B 通道）。
/// </summary>
public sealed record OnvifImagingSettings(
    double? Brightness = null,
    double? Contrast = null,
    double? ColorSaturation = null,
    double? Sharpness = null,
    string? WhiteBalanceMode = null,
    double? CrGain = null,
    double? CbGain = null);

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

        // §46：白平衡——只在有指定模式或增益時才放 WhiteBalance 元素。
        var wbMode = NormalizeWhiteBalanceMode(settings.WhiteBalanceMode);
        if (wbMode is not null || settings.CrGain is not null || settings.CbGain is not null)
        {
            var wb = new XElement(Imaging + "WhiteBalance");
            if (wbMode is not null)
            {
                wb.Add(new XElement(Imaging + "Mode", wbMode));
            }

            Add(wb, "CrGain", settings.CrGain);
            Add(wb, "CbGain", settings.CbGain);
            inner.Add(wb);
        }

        return new XElement(
            Imaging + "SetImagingSettings",
            new XElement(Imaging + "VideoSourceToken", videoSourceToken),
            inner);
    }

    /// <summary>解析 GetImagingSettings 回應（相容 ImagingSettings20 與舊版 ImagingSettings）。</summary>
    public static OnvifImagingSettings ParseSettings(XElement body)
    {
        ArgumentNullException.ThrowIfNull(body);

        var settings = body.DescendantsAndSelf().FirstOrDefault(e =>
            e.Name.LocalName is "ImagingSettings20" or "ImagingSettings");
        if (settings is null)
        {
            return new OnvifImagingSettings();
        }

        // §46：白平衡（Mode／CrGain／CbGain；部分廠牌用 RGain／BGain 別名）。
        string? wbMode = null;
        double? crGain = null;
        double? cbGain = null;
        var wb = settings.Elements().FirstOrDefault(e => e.Name.LocalName == "WhiteBalance");
        if (wb is not null)
        {
            wbMode = NormalizeWhiteBalanceMode(
                wb.Elements().FirstOrDefault(e => e.Name.LocalName == "Mode")?.Value);
            crGain = ReadDouble(wb, "CrGain") ?? ReadDouble(wb, "RGain");
            cbGain = ReadDouble(wb, "CbGain") ?? ReadDouble(wb, "BGain");
        }

        return new OnvifImagingSettings(
            ReadDouble(settings, "Brightness"),
            ReadDouble(settings, "Contrast"),
            ReadDouble(settings, "ColorSaturation"),
            ReadDouble(settings, "Sharpness"),
            wbMode,
            crGain,
            cbGain);
    }

    /// <summary>白平衡模式正規化（§46）：只認 Auto／Manual（大小寫無關），其餘回 null。</summary>
    public static string? NormalizeWhiteBalanceMode(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode))
        {
            return null;
        }

        var trimmed = mode.Trim();
        if (string.Equals(trimmed, "auto", StringComparison.OrdinalIgnoreCase))
        {
            return "Auto";
        }

        if (string.Equals(trimmed, "manual", StringComparison.OrdinalIgnoreCase))
        {
            return "Manual";
        }

        return null;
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
