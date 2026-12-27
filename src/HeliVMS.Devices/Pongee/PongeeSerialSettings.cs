namespace HeliVMS.Devices.Pongee;

/// <summary>
/// Pongee 控制器序列埠連線參數（§239；SDK §8）。
///
/// <para>
/// 文件確認：COM 設定 <c>N,8,1</c>；鮑率由卡機 <c>F4=990x</c> 決定（0＝9600、1＝4800 出廠預設、
/// 2＝2400、3＝19200）；位址 <c>F4=88aa</c>（00–99）；介面 RS-232／RS-422／RS-485（JP2 jumper）；
/// RS-422 多卡機（PCP832-X）要先開通道 <c>&lt;06&gt;A0n&lt;CR&gt;</c>（A00–A15）。
/// </para>
/// </summary>
public sealed record PongeeSerialSettings(
    string PortName,
    int BaudRate = 4800,
    int DataBits = 8,
    string Parity = "N",
    int StopBits = 1,
    string InterfaceMode = "rs232",
    int StationAddress = 0)
{
    public const string Rs232 = "rs232";
    public const string Rs422 = "rs422";
    public const string Rs485 = "rs485";

    public const int DefaultBaudRate = 4800;

    /// <summary>SDK §8 的 2400／4800／9600／19200，另加常見的 38400／57600／115200。</summary>
    public static readonly int[] AllowedBaudRates = [2400, 4800, 9600, 19200, 38400, 57600, 115200];

    public static readonly string[] AllowedInterfaceModes = [Rs232, Rs422, Rs485];

    public bool IsRs422 => string.Equals(InterfaceMode, Rs422, StringComparison.OrdinalIgnoreCase);

    public bool IsRs485 => string.Equals(InterfaceMode, Rs485, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// RS-422（PCP832-X）的通道號 0–15：每 16 個站號一組（<c>station_address / 16</c>）。
    /// <b>待實機確認</b>：文件只給 A00–A15，沒有明寫站號與通道的對應。
    /// </summary>
    public int Rs422Channel => Math.Clamp(StationAddress / 16, 0, 15);

    /// <summary>驗證埠名、鮑率、資料格式、介面與站號；不合法丟 <see cref="ArgumentException"/>。</summary>
    public void Validate()
    {
        if (!IsComPortName(PortName))
        {
            throw new ArgumentException("序列埠名稱必須是 COM1–COM256 的格式（例：COM3）。", nameof(PortName));
        }

        if (!AllowedBaudRates.Contains(BaudRate))
        {
            throw new ArgumentException($"鮑率必須是 {string.Join("／", AllowedBaudRates)} 之一。", nameof(BaudRate));
        }

        if (DataBits is not (7 or 8))
        {
            throw new ArgumentException("資料位元必須是 7 或 8。", nameof(DataBits));
        }

        if ((Parity ?? string.Empty).ToUpperInvariant() is not ("N" or "E" or "O"))
        {
            throw new ArgumentException("同位檢查必須是 N／E／O。", nameof(Parity));
        }

        if (StopBits is not (1 or 2))
        {
            throw new ArgumentException("停止位元必須是 1 或 2。", nameof(StopBits));
        }

        if (!AllowedInterfaceModes.Contains(InterfaceMode ?? string.Empty, StringComparer.OrdinalIgnoreCase))
        {
            throw new ArgumentException("序列埠介面必須是 rs232／rs422／rs485。", nameof(InterfaceMode));
        }

        if (StationAddress is < 0 or > 99)
        {
            throw new ArgumentOutOfRangeException(nameof(StationAddress), StationAddress, "站號必須在 0–99 之間。");
        }
    }

    private static bool IsComPortName(string? text)
    {
        var value = (text ?? string.Empty).Trim();
        if (!value.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || value.Length <= 3)
        {
            return false;
        }

        return int.TryParse(
            value[3..],
            System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture,
            out var number) && number is >= 1 and <= 256;
    }
}
