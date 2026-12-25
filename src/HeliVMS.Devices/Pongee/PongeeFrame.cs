namespace HeliVMS.Devices.Pongee;

/// <summary>
/// Pongee 門禁控制器協定封包（ProjPotocol.dll 還原，見 <c>ACCESS_CONTROL.md</c> §3.1／§8）。
/// 只實作已由反組譯逐指令確認的兩個命令：<c>&lt;05&gt;DOaa</c> 讀取一筆刷卡資料、<c>&lt;06&gt;DOaa</c> 開門；
/// 兩者都不加 CR LF（與手冊一致）。
/// 其餘命令（HM／PM／WS／WP／YS／FE／BC／PI／ZM／ZI／VM）只解到 token 骨架，欄位 layout 未經實機封包對照，
/// 這裡刻意不先寫——送錯封包會打到別的位址或讓卡機進入未預期的狀態。
/// </summary>
public static class PongeeFrame
{
    /// <summary>讀取命令的控制字元（ENQ）。</summary>
    public const byte ReadControl = 0x05;

    /// <summary>開門命令的控制字元（ACK）。</summary>
    public const byte OpenDoorControl = 0x06;

    /// <summary>讀取一筆刷卡資料：<c>&lt;05&gt;DOaa</c>，aa 為兩位卡機位址，不加 CR LF。</summary>
    public static byte[] ReadRequest(byte address) => Build(ReadControl, address);

    /// <summary>開門：<c>&lt;06&gt;DOaa</c>，aa 為兩位卡機位址，不加 CR LF。</summary>
    public static byte[] OpenDoor(byte address) => Build(OpenDoorControl, address);

    private static byte[] Build(byte control, byte address)
    {
        if (address > 99)
        {
            throw new ArgumentOutOfRangeException(
                nameof(address),
                address,
                "卡機位址必須在 00–99 之間（F4=88aa 只收兩位）。");
        }

        return
        [
            control,
            (byte)'D',
            (byte)'O',
            (byte)('0' + address / 10),
            (byte)('0' + address % 10),
        ];
    }
}
