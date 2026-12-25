namespace HeliVMS.Devices.Pongee;

/// <summary>
/// 控制器回的一筆刷卡記錄（§84）。欄位切法（Acs 的 <c>Mid(resp,pos,8)</c>）尚未經實機確認，
/// 所以 <see cref="Raw"/> 一定保留原樣；<see cref="Parsed"/> 為 false 時其餘欄位都只是佔位值。
/// </summary>
/// <param name="Raw">原始回應字串（去掉 CR LF）。</param>
/// <param name="CardId">卡號；未解析時等於原始字串。</param>
/// <param name="Direction">In／Out；未解析時為空字串（由門的預設方向補上）。</param>
/// <param name="Granted">是否放行；未解析時為 false（不猜測）。</param>
/// <param name="Reason">原因文字；未解析時為 <c>unparsed</c>。</param>
/// <param name="Parsed">欄位是否已由確認過的切法解出。</param>
public sealed record PongeeRecord(
    string Raw,
    string CardId,
    string Direction,
    bool Granted,
    string Reason,
    bool Parsed);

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
