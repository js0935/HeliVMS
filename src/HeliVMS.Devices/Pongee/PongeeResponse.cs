namespace HeliVMS.Devices.Pongee;

/// <summary>Pongee 回應種類（<c>T&lt;cc&gt;AA&lt;CR&gt;&lt;LF&gt;</c>，見 <c>ACCESS_CONTROL.md</c> §8）。</summary>
public enum PongeeResponseKind
{
    /// <summary>無資料：<c>T&lt;04&gt;00</c>。</summary>
    NoData,

    /// <summary>命令成功：<c>T&lt;06&gt;00</c>。</summary>
    Ack,

    /// <summary>刷卡記錄（欄位切法未經實機確認，整串保留在 <see cref="PongeeResponse.Raw"/>）。</summary>
    Record,

    /// <summary>未知狀態字元——保留原字元，不當成成功。</summary>
    Unknown,
}

/// <summary>
/// 一行 Pongee 回應的解析結果。
/// <para>
/// 只有 <c>04</c>（無資料）與 <c>06</c>（開門成功）是由文件確認的；其他狀態字元一律歸 <see cref="PongeeResponseKind.Unknown"/>，
/// 不猜測、不當成成功——猜錯會讓「開門失敗」看起來像「開門成功」。
/// </para>
/// </summary>
/// <param name="Kind">回應種類。</param>
/// <param name="Address">回應中的兩位位址；解析不出來時為 -1。</param>
/// <param name="StatusChar">回應的第二個字元（狀態字元）。</param>
/// <param name="Raw">原始回應文字（不含 CR LF）。</param>
public sealed record PongeeResponse(PongeeResponseKind Kind, int Address, char StatusChar, string Raw)
{
    /// <summary>是否為命令成功（<c>T&lt;06&gt;AA</c>）。</summary>
    public bool IsSuccess => Kind == PongeeResponseKind.Ack;

    /// <summary>是否為「無資料」（<c>T&lt;04&gt;AA</c>）。</summary>
    public bool IsNoData => Kind == PongeeResponseKind.NoData;

    /// <summary>是否為無法辨識的狀態字元（不當成成功，也不算確定的失敗代碼）。</summary>
    public bool IsUnknownStatus => Kind == PongeeResponseKind.Unknown;

    /// <summary>
    /// 解析一行「線路格式」的回應：允許結尾帶 <c>CR LF</c>（或只有 CR／LF），
    /// 去掉結尾換行後交給 <see cref="TryParse"/>。空字串／全空白回 <c>null</c>。
    /// </summary>
    public static PongeeResponse? TryParseWire(string? wire)
    {
        if (wire is null)
        {
            return null;
        }

        var trimmed = wire.TrimEnd('\r', '\n');
        if (trimmed.Length == 0)
        {
            return null;
        }

        return TryParse(trimmed);
    }

    /// <summary>
    /// 解析一行回應（已去掉 CR LF）。
    /// 以 <c>T</c> ＋控制字元開頭者視為回應框，其餘非空字串視為刷卡記錄；空字串回 <c>null</c>。
    /// </summary>
    public static PongeeResponse? TryParse(string? line)
    {
        if (string.IsNullOrEmpty(line))
        {
            return null;
        }

        if (line.Length >= 3 && line[0] == 'T' && line[1] < 0x20)
        {
            var status = line[1];
            var address = int.TryParse(line.AsSpan(2, Math.Min(2, line.Length - 2)), out var parsed) ? parsed : -1;
            var kind = status switch
            {
                '\u0004' => PongeeResponseKind.NoData,
                '\u0006' => PongeeResponseKind.Ack,
                _ => PongeeResponseKind.Unknown,
            };
            return new PongeeResponse(kind, address, status, line);
        }

        return new PongeeResponse(PongeeResponseKind.Record, -1, '\0', line);
    }
}
