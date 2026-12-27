namespace HeliVMS.Devices.Pongee;

/// <summary>
/// 序列埠的最小抽象（§239）：把 Win32 的 COM 埠包起來，測試可注入假埠（無硬體）。
/// <para>
/// <see cref="Read"/> 是<b>非阻塞式</b>的：沒有資料就回 0，由 <see cref="PongeeSerialTransport"/>
/// 用截止時間決定何時算逾時——這樣測試才能用「回 0 幾次再給資料」模擬分次讀與逾時。
/// </para>
/// </summary>
public interface IPongeeSerialPort : IDisposable
{
    bool IsOpen { get; }

    void Open();

    /// <summary>丟掉接收緩衝裡殘留的位元組（上一輪逾時留下的回應會讓下一筆問答對錯）。</summary>
    void DiscardInput();

    void Write(byte[] buffer);

    /// <summary>讀取目前可用的位元組；沒有資料回 0（不是阻塞到逾時）。</summary>
    int Read(byte[] buffer, int offset, int count);

    /// <summary>RS-485 半雙工方向切換：<c>true</c>＝發送、<c>false</c>＝接收；RS-232／RS-422 為 no-op。</summary>
    void SetDirection(bool transmit);
}
