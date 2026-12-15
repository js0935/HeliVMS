using System.IO;

namespace HeliVMS.Qctek.Nemo;

/// <summary>
/// 一條已接受的 NEMO 連線：命令、即時影像、PTZ 三個入口共用的四件事。
/// </summary>
/// <remarks>
/// <para>
/// 這四個值原本各自出現在三個 <c>RunSync</c> 的參數列裡，而它們的組合只有一個意思：
/// 「呼叫端為了分辨 NEMO／HTTP 已經讀掉 <see cref="Initial"/>、之後的診斷都掛在
/// <see cref="Remote"/> 上、日誌走 <see cref="Log"/>」。每次交棒都重排一次四個參數，
/// 等於每次都有機會把某一條連線的殘餘位元組或日誌接到另一條；而增加一個欄位（例如
/// 連線代號）要改三個簽名與十幾個呼叫點。收成一個型別之後，交棒是
/// <c>connection with { Initial = ... }</c>——「同一條連線、只換殘餘位元組」寫在型別上。
/// </para>
/// <para>
/// 回放通道刻意不用這個型別：它的參數是回放協議自己的旋鈕（起播段、seek 基準、
/// 接 live edge 的等待），把自己的旋鈕塞進連線型別只是把同一串參數換個地方排。
/// </para>
/// <para>
/// <see cref="Stream"/> 由呼叫端負責在取消時關閉：阻塞讀沒有取消權杖，關閉串流是
/// 唯一能打斷它的方式（見 <see cref="NemoSessionLoop"/> 的說明）。
/// </para>
/// </remarks>
/// <param name="Stream">已連上的串流（呼叫端負責關閉它以打斷阻塞讀）。</param>
/// <param name="Initial">呼叫端已經讀掉、尚未處理的位元組（分幀前必須先放進緩衝）。</param>
/// <param name="Remote">診斷用的對端位址。</param>
/// <param name="Log">可選的訊息記錄（<c>%TEMP%\helivms-qctek.log</c>）。</param>
public sealed record NemoConnection(
    Stream Stream,
    byte[] Initial,
    string Remote,
    Action<string>? Log = null);
