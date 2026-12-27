using HeliVMS.Alarms;
using HeliVMS.Shared.Models;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// YOLOv8 ONNX 引擎（<see cref="OnnxRuntimeCpuEngine"/>，§256）。
///
/// <para>
/// 真的推理需要 ONNX 模型檔與 ONNX Runtime 執行環境（本機不測）；本節測不需要模型的兩塊：
/// 建構子遇到不存在的模型檔或壞檔要明確失敗（不是靜默建出一個空引擎），以及
/// <c>Prepare</c> 的 BGR24 → letterbox 640×640／RGB／0–1／NCHW 前處理（含上下補零與
/// 放大／縮小兩種縮放、邊界裁切）。前處理是純算術，錯誤會讓框全歪，值得釘住。
/// </para>
/// </summary>
public sealed class OnnxRuntimeCpuEngineTests
{
    private const int InputSize = 640;

    private static VideoFrame SolidFrame(int width, int height, byte b, byte g, byte r)
    {
        var pixels = new byte[width * height * 3];
        for (var i = 0; i < width * height; i++)
        {
            pixels[i * 3] = b;
            pixels[i * 3 + 1] = g;
            pixels[i * 3 + 2] = r;
        }

        return new VideoFrame
        {
            Width = width,
            Height = height,
            Pixels = pixels,
            TimestampUtc = new DateTime(2026, 12, 28, 0, 0, 0, DateTimeKind.Utc),
        };
    }

    [Fact]
    public void 建構子遇到不存在的模型檔會丟例外()
    {
        var missing = Path.Combine(Path.GetTempPath(), $"helivms-no-model-{Guid.NewGuid():N}.onnx");

        var ex = Assert.ThrowsAny<Exception>(() => new OnnxRuntimeCpuEngine(missing));

        Assert.NotEmpty(ex.Message);
    }

    [Fact]
    public void 建構子遇到損壞的模型檔會丟例外()
    {
        var broken = Path.Combine(Path.GetTempPath(), $"helivms-broken-{Guid.NewGuid():N}.onnx");
        File.WriteAllBytes(broken, [1, 2, 3, 4, 5, 6, 7, 8]);
        try
        {
            Assert.ThrowsAny<Exception>(() => new OnnxRuntimeCpuEngine(broken));
        }
        finally
        {
            try { File.Delete(broken); } catch (IOException) { }
        }
    }

    [Fact]
    public void 前處理把寬螢幕縮小並上下補零且BGR轉成RGB正規化()
    {
        // 1280×720 → scale=0.5 → 640×360，padX=0、padY=140；B=255、G=0、R=128。
        var frame = SolidFrame(1280, 720, b: 255, g: 0, r: 128);

        var input = OnnxRuntimeCpuEngine.Prepare(frame);

        Assert.Equal(3 * InputSize * InputSize, input.Length);
        // 上補零區（第 0 列）全 0。
        for (var x = 0; x < InputSize; x += 97)
        {
            Assert.Equal(0f, input[x]);
            Assert.Equal(0f, input[InputSize * InputSize + x]);
            Assert.Equal(0f, input[2 * InputSize * InputSize + x]);
        }

        // 內容區起點（oy=140、ox=0）：R 通道 = 128/255、G = 0、B = 255/255 = 1。
        var idx = 140 * InputSize;
        Assert.Equal(128f / 255f, input[idx], precision: 4);
        Assert.Equal(0f, input[InputSize * InputSize + idx]);
        Assert.Equal(1f, input[2 * InputSize * InputSize + idx]);
        // 內容區最後一列（oy=140+359=499）有值，下一列（500）回到補零。
        Assert.Equal(128f / 255f, input[499 * InputSize], precision: 4);
        Assert.Equal(0f, input[500 * InputSize]);
    }

    [Fact]
    public void 前處理把窄畫面放大並左右補零()
    {
        // 320×480 → scale=min(2, 1.3333)=1.3333 → newW=427、newH=640，padX=(640-427)/2=106、padY=0。
        var frame = SolidFrame(320, 480, b: 0, g: 255, r: 0);

        var input = OnnxRuntimeCpuEngine.Prepare(frame);

        // 左補零區（ox < 106）為 0。
        Assert.Equal(0f, input[0]);
        Assert.Equal(0f, input[105]);
        // 內容區（ox=106）：G 通道 = 1。
        Assert.Equal(1f, input[InputSize * InputSize + 106]);
        // 右補零區（ox = 106+427 = 533 起）為 0。
        Assert.Equal(0f, input[InputSize * InputSize + 533]);
        // 高度佔滿（padY=0）：第 0 列的內容區（ox=106）就是 G=1，左補零區（ox=0）為 0。
        Assert.Equal(1f, input[InputSize * InputSize + 106]);
        Assert.Equal(0f, input[InputSize * InputSize]);
    }

    [Fact]
    public void 前處理遇到非整數縮放時邊界像素仍落在影格內不越界()
    {
        // 1000×700 → scale=min(0.64, 0.9143)=0.64 → newW=640、newH=448，padY=96。
        // 最右下內容像素的 srcX/srcY 會逼近邊界，驗證裁切不越界且該格有寫入。
        var frame = SolidFrame(1000, 700, b: 10, g: 20, r: 30);

        var input = OnnxRuntimeCpuEngine.Prepare(frame);

        var lastContentRow = 96 + 448 - 1;
        Assert.Equal(30f / 255f, input[lastContentRow * InputSize + 639], precision: 4);
        Assert.Equal(0f, input[(lastContentRow + 1) * InputSize + 639]);
        Assert.Equal(20f / 255f, input[InputSize * InputSize + lastContentRow * InputSize + 639], precision: 4);
        Assert.Equal(10f / 255f, input[2 * InputSize * InputSize + lastContentRow * InputSize + 639], precision: 4);
    }
}
