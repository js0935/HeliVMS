using System.Globalization;
using System.Xml.Linq;

namespace HeliVMS.Devices.Onvif;

/// <summary>
/// ONVIF Imaging 可調整的影像參數（§45／§46／§47）：只帶有值的欄位，<c>null</c>＝不改。
/// 白平衡（§46）：<see cref="WhiteBalanceMode"/> 為 <c>Auto</c>／<c>Manual</c>，
/// 手動時的增益是 <see cref="CrGain"/>（Cr／R 通道）與 <see cref="CbGain"/>（Cb／B 通道）。
/// 寬動態與日夜切換（§47）：<see cref="WideDynamicRangeMode"/> 為 <c>ON</c>／<c>OFF</c>、
/// <see cref="WideDynamicRangeLevel"/> 0～100；<see cref="IrCutFilter"/> 為 <c>ON</c>／<c>OFF</c>／<c>AUTO</c>。
/// </summary>
public sealed record OnvifImagingSettings(
    double? Brightness = null,
    double? Contrast = null,
    double? ColorSaturation = null,
    double? Sharpness = null,
    string? WhiteBalanceMode = null,
    double? CrGain = null,
    double? CbGain = null,
    string? WideDynamicRangeMode = null,
    double? WideDynamicRangeLevel = null,
    string? IrCutFilter = null);

/// <summary>ONVIF Imaging 數值可調範圍（§51）：Min／Max（含端點）。</summary>
public sealed record OnvifImagingRange(double Min, double Max)
{
    public bool Contains(double value) => value >= Min && value <= Max;

    public string Format() =>
        string.Format(CultureInfo.InvariantCulture, "{0:0.###}～{1:0.###}", Min, Max);
}

/// <summary>
/// ONVIF Imaging 設備回報的可調範圍（GetOptions，§51）：<c>null</c>＝設備沒回報該欄。
/// </summary>
public sealed record OnvifImagingOptions(
    OnvifImagingRange? Brightness = null,
    OnvifImagingRange? Contrast = null,
    OnvifImagingRange? ColorSaturation = null,
    OnvifImagingRange? Sharpness = null,
    OnvifImagingRange? WideDynamicRangeLevel = null,
    IReadOnlyList<string>? IrCutFilterModes = null);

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

    /// <summary>GetOptions 請求（§51：取各影像參數的可調範圍）。</summary>
    public static XElement BuildGetOptions(string videoSourceToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(videoSourceToken);
        return new XElement(
            Imaging + "GetOptions",
            new XElement(Imaging + "VideoSourceToken", videoSourceToken));
    }

    /// <summary>解析 GetOptions 回應（相容 ImagingOptions20 與舊版 ImagingOptions）。</summary>
    public static OnvifImagingOptions ParseOptions(XElement body)
    {
        ArgumentNullException.ThrowIfNull(body);

        var options = body.DescendantsAndSelf().FirstOrDefault(e =>
            e.Name.LocalName is "ImagingOptions20" or "ImagingOptions");
        if (options is null)
        {
            return new OnvifImagingOptions();
        }

        // WideDynamicRange 在 ver20 是 { Mode[], Level(IntRange) }，部分固件直接給 IntRange。
        var wdr = options.Elements().FirstOrDefault(e => e.Name.LocalName == "WideDynamicRange");
        var wdrLevel = wdr is null
            ? null
            : ReadRange(wdr, "Level") ?? ReadRangeElement(wdr);

        var modes = options.Descendants()
            .Where(e => e.Name.LocalName is "IrCutFilterMode" or "IrCutFilterModes")
            .Select(e => NormalizeIrCutFilter(e.Value))
            .Where(m => m is not null)
            .Select(m => m!)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return new OnvifImagingOptions(
            ReadRange(options, "Brightness"),
            ReadRange(options, "Contrast"),
            ReadRange(options, "ColorSaturation"),
            ReadRange(options, "Sharpness"),
            wdrLevel,
            modes.Count > 0 ? modes : null);
    }

    private static OnvifImagingRange? ReadRange(XElement parent, string name)
    {
        var node = parent.Elements().FirstOrDefault(e => e.Name.LocalName == name);
        return node is null ? null : ReadRangeElement(node);
    }

    private static OnvifImagingRange? ReadRangeElement(XElement node)
    {
        var min = ReadDouble(node, "Min");
        var max = ReadDouble(node, "Max");
        return min is { } lo && max is { } hi ? new OnvifImagingRange(lo, hi) : null;
    }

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

        // §47：寬動態（Mode ON／OFF＋Level 0～100）與日夜切換（IrCutFilter ON／OFF／AUTO）。
        var wdrMode = NormalizeOnOff(settings.WideDynamicRangeMode);
        if (wdrMode is not null || settings.WideDynamicRangeLevel is not null)
        {
            var wdr = new XElement(Imaging + "WideDynamicRange");
            if (wdrMode is not null)
            {
                wdr.Add(new XElement(Imaging + "Mode", wdrMode));
            }

            Add(wdr, "Level", settings.WideDynamicRangeLevel);
            inner.Add(wdr);
        }

        if (NormalizeIrCutFilter(settings.IrCutFilter) is { } irCut)
        {
            inner.Add(new XElement(Imaging + "IrCutFilter", irCut));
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

        // §47：寬動態與日夜切換。
        string? wdrMode = null;
        double? wdrLevel = null;
        var wdr = settings.Elements().FirstOrDefault(e => e.Name.LocalName == "WideDynamicRange");
        if (wdr is not null)
        {
            wdrMode = NormalizeOnOff(
                wdr.Elements().FirstOrDefault(e => e.Name.LocalName == "Mode")?.Value);
            wdrLevel = ReadDouble(wdr, "Level");
        }

        var irCut = NormalizeIrCutFilter(
            settings.Elements().FirstOrDefault(e => e.Name.LocalName == "IrCutFilter")?.Value);

        return new OnvifImagingSettings(
            ReadDouble(settings, "Brightness"),
            ReadDouble(settings, "Contrast"),
            ReadDouble(settings, "ColorSaturation"),
            ReadDouble(settings, "Sharpness"),
            wbMode,
            crGain,
            cbGain,
            wdrMode,
            wdrLevel,
            irCut);
    }

    /// <summary>ON／OFF 正規化（§47）：大小寫無關，其餘回 null。</summary>
    public static string? NormalizeOnOff(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        if (string.Equals(trimmed, "on", StringComparison.OrdinalIgnoreCase))
        {
            return "ON";
        }

        if (string.Equals(trimmed, "off", StringComparison.OrdinalIgnoreCase))
        {
            return "OFF";
        }

        return null;
    }

    /// <summary>日夜切換濾片正規化（§47）：只認 ON／OFF／AUTO（大小寫無關），其餘回 null。</summary>
    public static string? NormalizeIrCutFilter(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        if (string.Equals(trimmed, "on", StringComparison.OrdinalIgnoreCase))
        {
            return "ON";
        }

        if (string.Equals(trimmed, "off", StringComparison.OrdinalIgnoreCase))
        {
            return "OFF";
        }

        if (string.Equals(trimmed, "auto", StringComparison.OrdinalIgnoreCase))
        {
            return "AUTO";
        }

        return null;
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

/// <summary>
/// §56 只送與上次讀取值不同的欄位（純函式）。
/// </summary>
/// <remarks>
/// 讀取會把設備回報的所有欄位填進表單；若套用時把整份表單原樣送出，只改亮度的操作
/// 会把白平衡／寬動態／日夜切換也一起重送——部分相機對沒把握寫入的欄位整筆退件，
/// 而重送 <c>Auto</c> 白平衡又會把手動增益蓋掉。以「讀取到的值」為基準比對，
/// 相同的欄位不送；沒讀取過（<c>baseline == null</c>）或欄位空白時照舊語意處理。
/// </remarks>
public static class OnvifImagingDiff
{
    /// <summary>
    /// 回傳 <paramref name="current"/> 中真的與 <paramref name="baseline"/> 不同的欄位；
    /// <paramref name="baseline"/> 為 <c>null</c> 時原樣回傳 <paramref name="current"/>。
    /// 數值以顯示精度（三位小數）比較——設備回報 42.1234 在表單顯示成 42.123，
    /// 沒有動它不該被當成改成 42.123 而送出。
    /// </summary>
    public static OnvifImagingSettings SelectChanges(
        OnvifImagingSettings current,
        OnvifImagingSettings? baseline)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (baseline is null)
        {
            return current;
        }

        return new OnvifImagingSettings(
            Changed(current.Brightness, baseline.Brightness) ? current.Brightness : null,
            Changed(current.Contrast, baseline.Contrast) ? current.Contrast : null,
            Changed(current.ColorSaturation, baseline.ColorSaturation) ? current.ColorSaturation : null,
            Changed(current.Sharpness, baseline.Sharpness) ? current.Sharpness : null,
            Changed(current.WhiteBalanceMode, baseline.WhiteBalanceMode) ? current.WhiteBalanceMode : null,
            Changed(current.CrGain, baseline.CrGain) ? current.CrGain : null,
            Changed(current.CbGain, baseline.CbGain) ? current.CbGain : null,
            Changed(current.WideDynamicRangeMode, baseline.WideDynamicRangeMode) ? current.WideDynamicRangeMode : null,
            Changed(current.WideDynamicRangeLevel, baseline.WideDynamicRangeLevel) ? current.WideDynamicRangeLevel : null,
            Changed(current.IrCutFilter, baseline.IrCutFilter) ? current.IrCutFilter : null);
    }

    /// <summary>這份設定沒有任何要送的欄位（全為 null）。</summary>
    public static bool IsEmpty(OnvifImagingSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings == new OnvifImagingSettings();
    }

    private static bool Changed(double? current, double? baseline)
    {
        if (current is null)
        {
            return false;
        }

        if (baseline is null)
        {
            return true;
        }

        return Math.Round(current.Value, 3) != Math.Round(baseline.Value, 3);
    }

    private static bool Changed(string? current, string? baseline)
    {
        if (current is null)
        {
            return false;
        }

        return baseline is null
            || !string.Equals(current, baseline, StringComparison.OrdinalIgnoreCase);
    }
}
