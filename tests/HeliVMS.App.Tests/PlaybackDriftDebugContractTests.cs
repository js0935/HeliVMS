namespace HeliVMS.App.Tests;

/// <summary>
/// §40 回放落後母鐘秒數（除錯開關，預設關）：開著時每格 OSD 附上落後秒數、
/// 關著時與原本完全相同；設定 <c>playback.debug_drift</c>，每 5 秒重讀一次。
/// </summary>
public sealed class PlaybackDriftDebugContractTests
{
    private const string Code = "src/HeliVMS.App/PlaybackWindow.xaml.cs";

    [Fact]
    public void 除錯開關開著時每格OSD附上落後母鐘秒數()
    {
        var source = SourceContract.Read(Code);

        Assert.Contains("_showDriftDebug = new SettingsRepository(_store).Get(PlaybackDriftLabel.SettingKey) == \"1\";", source);

        var frame = SourceContract.BodyOf(source, "OnPaneFrame");
        Assert.Contains("if (_showDriftDebug)", frame);
        Assert.Contains("osdText += PlaybackDriftLabel.Format(pane.LastDriftSeconds);", frame);

        var diag = SourceContract.BodyOf(source, "WritePaneDiagnostics");
        Assert.Contains("PlaybackDriftLabel.SettingKey", diag);
    }
}
