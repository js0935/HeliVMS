using HeliVMS.Alarms;

namespace HeliVMS.Alarms.Tests;

/// <summary>環境變數會影響行程全域狀態，這一組單獨跑不與其他測試類別並行。</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class DetectionModelEnvCollection
{
    public const string Name = "DetectionModelEnv";
}

/// <summary>
/// AI 模型檔的尋找順序（<see cref="DetectionModelResolver"/>，§222）。
///
/// <para>
/// 順序是「<c>HELIVMS_MODEL_PATH</c> → 資料根目錄 <c>models\yolov8n.onnx</c> → <c>C:\HeliVMSData\models\</c>」。
/// 現場換模型就是靠環境變數覆寫；順序反了會出現「明明指了模型檔，跑的還是舊的」。
/// </para>
/// </summary>
[Collection(DetectionModelEnvCollection.Name)]
public class DetectionModelResolverTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string? _previousModelPath;
    private readonly string? _previousDataRoot;

    public DetectionModelResolverTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"helivms-modelres-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
        _previousModelPath = Environment.GetEnvironmentVariable("HELIVMS_MODEL_PATH");
        _previousDataRoot = Environment.GetEnvironmentVariable("HELIVMS_DATA_ROOT");
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("HELIVMS_MODEL_PATH", _previousModelPath);
        Environment.SetEnvironmentVariable("HELIVMS_DATA_ROOT", _previousDataRoot);
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void 環境變數指定的模型檔優先於資料根目錄()
    {
        var envModel = WriteModel(Path.Combine(_tempRoot, "env"), "custom.onnx");
        WriteModel(Path.Combine(_tempRoot, "data", "models"), DetectionModelResolver.DefaultFileName);
        Environment.SetEnvironmentVariable("HELIVMS_MODEL_PATH", envModel);
        Environment.SetEnvironmentVariable("HELIVMS_DATA_ROOT", Path.Combine(_tempRoot, "data"));

        var resolved = DetectionModelResolver.TryResolve();

        Assert.Equal(envModel, resolved);
    }

    [Fact]
    public void 環境變數指向不存在的檔時退回資料根目錄的預設模型()
    {
        var dataModel = WriteModel(Path.Combine(_tempRoot, "data", "models"), DetectionModelResolver.DefaultFileName);
        Environment.SetEnvironmentVariable("HELIVMS_MODEL_PATH", Path.Combine(_tempRoot, "no-such.onnx"));
        Environment.SetEnvironmentVariable("HELIVMS_DATA_ROOT", Path.Combine(_tempRoot, "data"));

        var resolved = DetectionModelResolver.TryResolve();

        Assert.Equal(dataModel, resolved);
    }

    [Fact]
    public void 環境變數是空白時仍會找資料根目錄()
    {
        var dataModel = WriteModel(Path.Combine(_tempRoot, "data", "models"), DetectionModelResolver.DefaultFileName);
        Environment.SetEnvironmentVariable("HELIVMS_MODEL_PATH", "   ");
        Environment.SetEnvironmentVariable("HELIVMS_DATA_ROOT", Path.Combine(_tempRoot, "data"));

        var resolved = DetectionModelResolver.TryResolve();

        Assert.Equal(dataModel, resolved);
    }

    [Fact]
    public void 候選都不存在時退回C槽資料夾的預設模型或回空值()
    {
        Environment.SetEnvironmentVariable("HELIVMS_MODEL_PATH", null);
        Environment.SetEnvironmentVariable("HELIVMS_DATA_ROOT", Path.Combine(_tempRoot, "empty"));
        var fallback = Path.Combine("C:", "HeliVMSData", "models", DetectionModelResolver.DefaultFileName);

        var resolved = DetectionModelResolver.TryResolve();

        // 本機若真的裝了預設模型就是它，否則 null——兩種都是「沒有其他候選可用」的正確結果。
        Assert.Equal(File.Exists(fallback) ? fallback : null, resolved);
    }

    private static string WriteModel(string dir, string fileName)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, fileName);
        File.WriteAllBytes(path, [1, 2, 3, 4]);
        return path;
    }
}
