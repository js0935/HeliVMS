using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// §26 軌跡巡航（PTZ 連續移動路徑）的契約：巡航視窗可選「連續移動」步驟、
/// 存檔帶速度向量、主機把步驟轉成 <c>PatrolMove</c>、ONVIF 執行器真的送 ContinuousMove 並 Stop。
/// </summary>
public sealed class PatrolMoveContractTests
{
    private const string Xaml = "src/HeliVMS.App/PatrolWindow.xaml";
    private const string Code = "src/HeliVMS.App/PatrolWindow.xaml.cs";
    private const string Host = "src/HeliVMS.App/Services/PatrolHostService.cs";
    private const string Executor = "src/HeliVMS.Devices/Ptz/OnvifPtzExecutor.cs";
    private const string Runner = "src/HeliVMS.Devices/Ptz/PatrolRunner.cs";

    [Fact]
    public void 巡航視窗可加入連續移動步驟()
    {
        var xaml = SourceContract.Read(Xaml);
        foreach (var name in new[]
                 {
                     "PatrolStepKindCombo", "PatrolMovePanel", "PatrolPanBox",
                     "PatrolTiltBox", "PatrolZoomBox", "PatrolMoveHintText",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        var code = SourceContract.Read(Code);

        // 連續移動步驟：秒數 > 0、三軸 -1～1 且至少一軸非 0，存進 PresetRow 的三軸欄。
        var add = SourceContract.BodyOf(code, "OnAddPresetClicked");
        Assert.Contains("IsMoveStepSelected", add);
        Assert.Contains("Patrol.BadMoveSeconds", add);
        Assert.Contains("Patrol.BadMoveAxis", add);
        Assert.Contains("PatrolMove.Normalize(pan, tilt, zoom)", add);
        Assert.Contains("new PresetRow(_steps.Count + 1, string.Empty, dwell, move.Pan, move.Tilt, move.Zoom)", add);

        var save = SourceContract.BodyOf(code, "OnSaveClicked");
        Assert.Contains("new PatrolStepRow(s.PresetName, s.DwellSeconds, s.Pan, s.Tilt, s.Zoom)", save);

        var load = SourceContract.BodyOf(code, "LoadPlan");
        Assert.Contains("new PresetRow(i + 1, s.PresetName, s.DwellSeconds, s.Pan, s.Tilt, s.Zoom)", load);

        var kind = SourceContract.BodyOf(code, "OnStepKindChanged");
        Assert.Contains("PatrolMovePanel.Visibility", kind);
        Assert.Contains("PatrolPresetNameBox.Visibility", kind);
    }

    [Fact]
    public void 巡航主機會把軌跡步驟轉成連續移動並顯示在狀態列()
    {
        var host = SourceContract.Read(Host);

        var entry = SourceContract.BodyOf(host, "Entry");
        Assert.Contains("s.IsMove", entry);
        Assert.Contains("PatrolMove.Normalize(s.Pan ?? 0, s.Tilt ?? 0, s.Zoom ?? 0)", entry);

        var status = SourceContract.BodyOf(host, "Status");
        Assert.Contains("StepLabel(", status);
        var label = SourceContract.BodyOf(host, "StepLabel");
        Assert.Contains("Patrol.StepMove", label);
    }

    [Fact]
    public void 軌跡步驟由ONVIF連續移動並保證停止()
    {
        var executor = SourceContract.Read(Executor);
        var move = SourceContract.BodyOf(executor, "ContinuousMoveAsync");
        Assert.Contains("_device.ContinuousMoveAsync(_profileToken, move.Pan, move.Tilt, move.Zoom, ct)", move);
        Assert.Contains("await Task.Delay(duration, ct)", move);
        Assert.Contains("await _device.StopPtzAsync(_profileToken, CancellationToken.None)", move);
        // Stop 一定要在 finally：取消或例外都不能讓攝影機一直轉。
        Assert.Contains("finally", move);

        var runner = SourceContract.BodyOf(SourceContract.Read(Runner), "TickOnceAsync");
        Assert.Contains("PatrolActionKind.Move", runner);
        Assert.Contains("_executor.ContinuousMoveAsync(move, action.Remaining ?? TimeSpan.Zero, ct)", runner);
    }

    [Fact]
    public void 軌跡巡航三語字串齊備()
    {
        foreach (var key in new[]
                 {
                     "Patrol.StepKind", "Patrol.StepKindPreset", "Patrol.StepKindMove", "Patrol.StepMove",
                     "Patrol.Pan", "Patrol.Tilt", "Patrol.Zoom", "Patrol.MoveHint",
                     "Patrol.BadMoveSeconds", "Patrol.BadMoveAxis", "Patrol.AddedMove",
                 })
        {
            foreach (var lang in I18n.Languages)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }
    }
}
