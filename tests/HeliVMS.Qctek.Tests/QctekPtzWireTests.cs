using System.Text;
using HeliVMS.Qctek.Nemo;

namespace HeliVMS.Qctek.Tests;

/// <summary>
/// PTZ raw 連線的分幀與殘尾解析（<see cref="QctekPtzWire"/>，§233）。
///
/// <para>
/// PTZ 走另一條 TCP 連線，命令是「ASCII 文字＋結尾 NUL」，沒有 NEMO 標頭。這支純函式
/// 原本沒有任何直接測試（只被連線迴圈間接走到），而它的每個狀態都對應一種現場症狀：
/// 前導 NUL 沒吃掉＝第一條命令就解析失敗；不可列印位元組沒擋＝把別的協議當 PTZ；
/// 超過上限沒擋＝對端不是講這個協議卻一直收；EOF 殘尾（<c>PTZ_DisConnect</c> 不帶 NUL）
/// 沒當成最後一條命令＝連線關不掉。
/// </para>
/// </summary>
public class QctekPtzWireTests
{
    private static byte[] Bytes(string text) => Encoding.ASCII.GetBytes(text);

    [Fact]
    public void 命令以NUL結尾時回Command且消耗含結尾NUL的位元組數()
    {
        var frame = QctekPtzWire.Next([.. Bytes("PTZ_Up"), 0]);

        Assert.Equal(QctekPtzFrameStatus.Command, frame.Status);
        Assert.Equal("PTZ_Up", frame.Command);
        Assert.Equal(7, frame.Consumed);
    }

    [Fact]
    public void 前導NUL被吃掉後面的命令仍解析得出來()
    {
        var frame = QctekPtzWire.Next([0, 0, .. Bytes("PTZ_Up"), 0]);

        Assert.Equal(QctekPtzFrameStatus.Command, frame.Status);
        Assert.Equal("PTZ_Up", frame.Command);
        Assert.Equal(9, frame.Consumed);
    }

    [Fact]
    public void 全是NUL時回Empty並吃掉全部()
    {
        var frame = QctekPtzWire.Next([0, 0, 0]);

        Assert.Equal(QctekPtzFrameStatus.Empty, frame.Status);
        Assert.Equal(string.Empty, frame.Command);
        Assert.Equal(3, frame.Consumed);
    }

    [Fact]
    public void 還沒有結尾NUL時回Incomplete且不消耗()
    {
        var frame = QctekPtzWire.Next(Bytes("PTZ_Up"));

        Assert.Equal(QctekPtzFrameStatus.Incomplete, frame.Status);
        Assert.Equal(0, frame.Consumed);
    }

    [Fact]
    public void 不可列印位元組回Invalid()
    {
        var frame = QctekPtzWire.Next([.. Bytes("PTZ_"), 0x07, (byte)'U', 0]);

        Assert.Equal(QctekPtzFrameStatus.Invalid, frame.Status);
        Assert.Equal(4, frame.Consumed);
    }

    [Fact]
    public void 命令超過長度上限回TooLong()
    {
        var data = new byte[QctekPtzWire.MaxRawCommandLength + 1];
        Array.Fill(data, (byte)'A');

        var frame = QctekPtzWire.Next(data);

        Assert.Equal(QctekPtzFrameStatus.TooLong, frame.Status);
        Assert.Equal(QctekPtzWire.MaxRawCommandLength + 1, frame.Consumed);
    }

    [Fact]
    public void EOF殘尾的斷線命令會被當成最後一條命令()
    {
        var tail = QctekPtzWire.ParseTail(Bytes("PTZ_DisConnect"));

        Assert.Equal(QctekPtzAction.Disconnect, tail!.Value.Action);
    }

    [Fact]
    public void EOF殘尾只有NUL或空白時回空值()
    {
        Assert.Null(QctekPtzWire.ParseTail([0, 0, 0]));
        Assert.Null(QctekPtzWire.ParseTail(Bytes("   ")));
    }

    [Fact]
    public void EOF殘尾含不可列印位元組或超長時回空值()
    {
        Assert.Null(QctekPtzWire.ParseTail([.. Bytes("PTZ_"), 0x07]));
        Assert.Null(QctekPtzWire.ParseTail(new byte[QctekPtzWire.MaxRawCommandLength + 1].Select(_ => (byte)'A').ToArray()));
    }
}
