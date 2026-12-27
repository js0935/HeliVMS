using HeliVMS.Qctek.Nemo;

namespace HeliVMS.Qctek.Tests;

/// <summary>
/// PTZ 控制器（<see cref="QctekPtzController"/>）與向量表的邊界（§234）。
///
/// <para>
/// 這幾條是「面板按得下去但攝影機沒反應」與「按鍵盤某些方向沒用」的來源：動詞表漏一個
/// 就會被當成未知命令（不回任何位元組，客戶端繼續送下一條）；預設點數量探測失敗若往上拋，
/// 整個 <c>PTZ_Connect</c> 會變成連線中斷；裝置端執行失敗若往上拋，PTZ 迴圈會整條收掉。
/// </para>
/// </summary>
public class QctekPtzControllerEdgeTests
{
    private sealed class FakePtzDevice : IQctekPtzDevice
    {
        public bool Supported { get; set; } = true;

        public bool PresetCountThrows { get; set; }

        public Func<QctekPtzCommand, bool> Handler { get; set; } = _ => true;

        public List<QctekPtzCommand> Executed { get; } = [];

        public bool IsSupported(int channelIndex) => Supported;

        public int GetPresetCount(int channelIndex) =>
            PresetCountThrows ? throw new IOException("離線") : 8;

        public bool Execute(int channelIndex, QctekPtzCommand command, double speedScale)
        {
            Executed.Add(command);
            return Handler(command);
        }
    }

    [Theory]
    [InlineData("PTZ_Down", QctekPtzAction.Down)]
    [InlineData("PTZ_UPPERRIGHT", QctekPtzAction.UpperRight)]
    [InlineData("PTZ_LOWERLEFT", QctekPtzAction.LowerLeft)]
    [InlineData("PTZ_ZoomOut", QctekPtzAction.ZoomOut)]
    [InlineData("PTZ_FocusIn", QctekPtzAction.FocusIn)]
    [InlineData("PTZ_FocusOut", QctekPtzAction.FocusOut)]
    public void 剩餘的方向與對焦動詞都解析成對應動作(string verb, QctekPtzAction expected)
    {
        var command = QctekPtzCommand.Parse(verb);

        Assert.Equal(expected, command.Action);
        Assert.NotEqual(QctekPtzAction.Unknown, command.Action);
    }

    [Fact]
    public void 四個對角線各有對應的正負號向量()
    {
        var d = QctekPtzVectors.Diagonal;

        Assert.Equal((-d, d, 0d), QctekPtzVectors.Vector(QctekPtzAction.UpperLeft));
        Assert.Equal((d, d, 0d), QctekPtzVectors.Vector(QctekPtzAction.UpperRight));
        Assert.Equal((-d, -d, 0d), QctekPtzVectors.Vector(QctekPtzAction.LowerLeft));
        Assert.Equal((d, -d, 0d), QctekPtzVectors.Vector(QctekPtzAction.LowerRight));
    }

    /// <summary>預設點數量探測失敗（攝影機離線）時回 0 個，而不是讓 PTZ_Connect 變成連線中斷。</summary>
    [Fact]
    public void 預設點數量探測失敗時回零而不是讓連線失敗()
    {
        var device = new FakePtzDevice { PresetCountThrows = true };
        var controller = new QctekPtzController(device);

        var state = controller.Connect(0);

        Assert.NotNull(state);
        Assert.True(state!.Value.Supported);
        Assert.Equal(0, state.Value.PresetCount);
    }

    [Fact]
    public void 狀態快照帶出目前速度與自動巡航狀態()
    {
        var device = new FakePtzDevice();
        var controller = new QctekPtzController(device);

        controller.Apply(0, QctekPtzCommand.Parse("PTZ_SetSpeed 3 "));
        controller.Apply(0, QctekPtzCommand.Parse("PTZ_AutoPan"));

        var snapshot = controller.Snapshot(0);

        Assert.True(snapshot.Supported);
        Assert.Equal(3, snapshot.Speed);
        Assert.True(snapshot.AutoPan);
    }

    /// <summary>
    /// 裝置端執行失敗（逾時、攝影機拒收）不該中斷 PTZ 迴圈：真機對失敗的動作同樣只回 0 個位元組，
    /// 客戶端繼續送下一條；例外若往上冒，整條 PTZ 連線會被收掉（§234）。
    /// </summary>
    [Fact]
    public void 裝置執行動作丟例外時不會往外拋且不記成成功()
    {
        var device = new FakePtzDevice { Handler = _ => throw new IOException("裝置逾時") };
        var controller = new QctekPtzController(device);

        controller.Apply(0, QctekPtzCommand.Parse("PTZ_Up"));

        controller.Apply(0, QctekPtzCommand.Parse("PTZ_AutoPan"));
        Assert.False(controller.Connect(0)!.Value.AutoPan, "失敗的自動巡航不能被記成開啟");
        Assert.Contains(device.Executed, c => c.Action == QctekPtzAction.Up);
    }
}
