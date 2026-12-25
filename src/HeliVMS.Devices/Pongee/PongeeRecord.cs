using System.Text;

namespace HeliVMS.Devices.Pongee;

/// <summary>
/// 控制器回的一筆刷卡記錄（§84／§106）。欄位切法（Acs 的 <c>Mid(resp,pos,8)</c>）尚未經實機確認，
/// 所以 <see cref="Raw"/> 一定保留原樣；<see cref="Parsed"/> 為 false 時其餘欄位都只是佔位值。
/// </summary>
/// <param name="Raw">原始回應字串（去掉 CR LF）。</param>
/// <param name="CardId">卡號；未解析時等於原始字串。</param>
/// <param name="Direction">In／Out；未解析時為空字串（由門的預設方向補上）。</param>
/// <param name="Granted">是否放行；未解析時為 false（不猜測）。</param>
/// <param name="Reason">原因文字；未解析時為 <c>unparsed</c>。</param>
/// <param name="Parsed">欄位是否已由確認過的切法解出。</param>
/// <param name="Prefix">前 7 個字元（前置段；§106）。</param>
/// <param name="Payload">第 8 個字元起的資料段。</param>
/// <param name="Marker">資料段內的已知標記（<c>695</c>／<c>85</c>／<c>372</c>）。</param>
/// <param name="TypeCode">標記後第 3 個字元的型別碼（<c>L</c>／<c>M</c>／<c>N</c>／<c>P</c>）。</param>
/// <param name="CapacityCode">型別碼換算的數值（1000／10000／32000／8000）；語意待實機確認。</param>
/// <param name="RawHex">原始位元組的十六進位（以空白分隔）。</param>
public sealed record PongeeRecord(
    string Raw,
    string CardId,
    string Direction,
    bool Granted,
    string Reason,
    bool Parsed,
    string Prefix = "",
    string Payload = "",
    string? Marker = null,
    char? TypeCode = null,
    int? CapacityCode = null,
    string RawHex = "");

/// <summary>把一行刷卡記錄字串解成 <see cref="PongeeRecord"/>。</summary>
public interface IPongeeRecordParser
{
    PongeeRecord Parse(string raw);
}

/// <summary>
/// 預設解析器：欄位切法未經實機確認前**只保留原始字串**，卡號暫用原始字串，
/// 方向交給門的預設值，放行一律 false（不猜成功）。等 §88 從反組譯／實機封包對出切法後，
/// 再換成真正的解析器——歷史資料已存 <c>door_events.raw</c>，可以離線重解。
/// </summary>
public sealed class PongeeRawRecordParser : IPongeeRecordParser
{
    public const string UnparsedReason = "unparsed";

    /// <inheritdoc />
    public PongeeRecord Parse(string raw)
    {
        var text = raw?.Trim() ?? string.Empty;
        return new PongeeRecord(text, text, string.Empty, false, UnparsedReason, false);
    }
}

/// <summary>
/// 刷卡記錄解析骨架（§106）：依 §89.6 已確認的結構切出前置段與資料段，並辨識已知標記與型別碼；
/// **卡號／時間／門號／放行與否仍未知**，一律回 <c>Parsed=false</c> 並保留原始字串與十六進位，
/// 等實機封包（<c>PONGEE-DECODE-PLAYBOOK.md</c> D1–D4）確認後再補。
/// <para>
/// 已確認的結構（來自 <c>0x54acc0</c> 反組譯）：前 7 個字元是前置段、第 8 個字元起是資料段
/// （<c>Mid(resp, 8)</c>）；資料段內有 <c>695</c>／<c>85</c>／<c>372</c> 三種標記，
/// 標記後第 3 個字元是 1 字元型別碼，<c>L</c>／<c>M</c>／<c>N</c>／<c>P</c> 分別換算
/// <c>1000</c>／<c>10000</c>／<c>32000</c>／<c>8000</c>。
/// </para>
/// </summary>
public sealed class PongeeRecordParser : IPongeeRecordParser
{
    /// <summary>前置段長度（前 7 個字元；<c>Mid(resp, 8)</c>）。</summary>
    public const int PrefixLength = 7;

    /// <summary>已知標記（依比對順序；同時出現時取最早出現者，同位置取較長者）。</summary>
    public static readonly IReadOnlyList<string> Markers = ["695", "372", "85"];

    /// <summary>標記之後幾個字元是型別碼（0 起算：<c>Mid(resp, InStr + 3, 1)</c>）。</summary>
    public const int TypeCodeOffset = 3;

    public const string ReasonEmpty = "empty";
    public const string ReasonFrame = "frame";
    public const string ReasonTooShort = "too-short";
    public const string ReasonNoMarker = "no-marker";
    public const string ReasonMarkerOnly = "marker-only";
    public const string ReasonOk = "ok";

    /// <summary>型別碼 → 數值（語意待實機確認：可能是容量或機型代碼）。</summary>
    public static int? CapacityOf(char? typeCode) => typeCode switch
    {
        'L' => 1000,
        'M' => 10000,
        'N' => 32000,
        'P' => 8000,
        _ => null,
    };

    /// <inheritdoc />
    public PongeeRecord Parse(string raw)
    {
        // 結尾的 CR/LF 是傳輸層的換行（Web 貼上的字串常帶），不屬於記錄內容。
        var text = (raw ?? string.Empty).TrimEnd('\r', '\n');
        var hex = ToHex(text);
        if (text.Length == 0)
        {
            return new PongeeRecord(text, text, string.Empty, false, ReasonEmpty, false, RawHex: hex);
        }

        // T<cc>AA 是回應框（04＝無資料、06＝開門成功、其他未知），不是刷卡記錄。
        if (text.Length >= 2 && text[0] == 'T' && text[1] < 0x20)
        {
            return new PongeeRecord(text, text, string.Empty, false, $"{ReasonFrame}:0x{(int)text[1]:X2}", false, RawHex: hex);
        }

        if (text.Length <= PrefixLength)
        {
            return new PongeeRecord(text, text, string.Empty, false, ReasonTooShort, false, RawHex: hex);
        }

        var prefix = text[..PrefixLength];
        var payload = text[PrefixLength..];

        var (marker, markerIndex) = FindMarker(text);
        if (marker is null)
        {
            return new PongeeRecord(text, text, string.Empty, false, ReasonNoMarker, false, prefix, payload, RawHex: hex);
        }

        var typeIndex = markerIndex + TypeCodeOffset;
        if (typeIndex >= text.Length)
        {
            return new PongeeRecord(text, text, string.Empty, false, ReasonMarkerOnly, false, prefix, payload, marker, RawHex: hex);
        }

        var typeCode = text[typeIndex];
        var capacity = CapacityOf(typeCode);

        // TODO(D1–D4)：卡號／時間／門號／放行與否的位移尚未確認，這裡不猜；
        // 卡號暫用原始字串、方向留空（由門的預設方向補）、放行一律 false。
        return new PongeeRecord(
            text,
            text,
            string.Empty,
            false,
            ReasonOk,
            false,
            prefix,
            payload,
            marker,
            typeCode,
            capacity,
            hex);
    }

    private static (string? Marker, int Index) FindMarker(string text)
    {
        string? best = null;
        var bestIndex = int.MaxValue;
        foreach (var marker in Markers)
        {
            var index = text.IndexOf(marker, StringComparison.Ordinal);
            if (index < 0)
            {
                continue;
            }

            if (index < bestIndex || (index == bestIndex && best is not null && marker.Length > best.Length))
            {
                best = marker;
                bestIndex = index;
            }
        }

        return (best, bestIndex);
    }

    private static string ToHex(string text)
    {
        // 用 UTF-8 而不是 ASCII：非 ASCII 字元在 ASCII 會全變成 0x3F，十六進位就對不上貼上的內容。
        var bytes = Encoding.UTF8.GetBytes(text);
        var parts = new string[bytes.Length];
        for (var i = 0; i < bytes.Length; i++)
        {
            parts[i] = bytes[i].ToString("X2");
        }

        return string.Join(' ', parts);
    }
}
