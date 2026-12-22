using HeliVMS.Alarms;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// §41 移動偵測區域遮罩：遮罩外的變動不算、遮罩內照比例算、全關＝沒有偵測區域、
/// 沒有遮罩時與原本（變動格數／總格數）完全相同。
/// </summary>
public class MotionMaskDetectionTests
{
    private const int Width = 160;
    private const int Height = 120;

    private static VideoFrame Frame(byte[] pixels) => new()
    {
        Width = Width,
        Height = Height,
        Pixels = pixels,
        TimestampUtc = DateTime.UtcNow,
        PtsMs = 0,
    };

    private static byte[] Flat(byte value = 80)
    {
        var px = new byte[Width * Height * 3];
        Array.Fill(px, value);
        return px;
    }

    /// <summary>把第 (gx, gy) 格取樣點附近 3×3 的像素換成 value（讓那一格與前幀不同）。</summary>
    private static void PaintCell(byte[] px, int gx, int gy, byte value)
    {
        var cx = (Width - 1) * gx / 16;
        var cy = (Height - 1) * gy / 16;
        for (var y = Math.Max(0, cy - 1); y <= Math.Min(Height - 1, cy + 1); y++)
        {
            for (var x = Math.Max(0, cx - 1); x <= Math.Min(Width - 1, cx + 1); x++)
            {
                var i = (y * Width + x) * 3;
                px[i] = value;
                px[i + 1] = value;
                px[i + 2] = value;
            }
        }
    }

    private static bool[] MaskWith(params (int Gx, int Gy)[] cells)
    {
        var mask = new bool[MotionMask.Cells];
        foreach (var (gx, gy) in cells)
        {
            mask[gy * 16 + gx] = true;
        }

        return mask;
    }

    [Fact]
    public void 遮罩外的變動不算而遮罩內才算()
    {
        var det = new FrameDifferenceMotionDetector(0.5, MaskWith((0, 0)));

        var f1 = Flat();
        Assert.Equal(0, det.Update(Frame(f1))); // 預熱

        // 遮罩外（右下角）大變動 → 不算。
        var f2 = (byte[])f1.Clone();
        PaintCell(f2, 15, 15, 250);
        Assert.Equal(0, det.Update(Frame(f2)));

        // 遮罩內（左上角）變動 → 1/1 格 = 1.0 → 觸發。
        var f3 = (byte[])f2.Clone();
        PaintCell(f3, 0, 0, 250);
        var ratio = det.Update(Frame(f3));
        Assert.Equal(1.0, ratio, 3);
        Assert.True(det.IsMotion(ratio));
    }

    [Fact]
    public void 遮罩全關等於沒有偵測區域()
    {
        var det = new FrameDifferenceMotionDetector(0.5, new bool[MotionMask.Cells]);

        var f1 = Flat();
        det.Update(Frame(f1));

        var f2 = Flat(250);
        Assert.Equal(0, det.Update(Frame(f2)));
    }

    [Fact]
    public void 沒有遮罩時比例與原本相同()
    {
        var det = new FrameDifferenceMotionDetector(0.5);

        var f1 = Flat();
        det.Update(Frame(f1));

        var f2 = (byte[])f1.Clone();
        PaintCell(f2, 3, 4, 250);
        Assert.Equal(1.0 / MotionMask.Cells, det.Update(Frame(f2)), 4);
    }
}
