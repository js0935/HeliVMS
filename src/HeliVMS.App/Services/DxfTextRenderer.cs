using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using HeliVMS.Shared;

namespace HeliVMS.App.Services;

/// <summary>
/// DXF 非 ASCII 文字（中文等）的點陣化：用 GDI+ 的系統字型畫成一塊點陣，交給
/// <see cref="MapDxfRasterizer"/> 對齊、旋轉貼上。
/// </summary>
/// <remarks>
/// <para>
/// <see cref="HeliVMS.Shared"/> 沒有字型引擎，內建 5×7 點陣字型只有 ASCII；平面圖上的房間名
/// 幾乎都是中文，之前整段略過（匯入後的圖只有牆、沒有標註）。這裡在桌面端補上字型引擎，
/// 不把 Windows-only 的 <c>System.Drawing.Common</c> 帶進 Shared（那會讓所有測試與跨平台組建都跟著相依）。
/// </para>
/// <para>
/// 找不到任何可用字型時回 <c>null</c>，呼叫端退回 5×7 ASCII 字型（非 ASCII 略過），不畫成方框。
/// </para>
/// </remarks>
public static class DxfTextRenderer
{
    /// <summary>繁體中文優先；其次簡體／新細明體；都沒有時回 <c>null</c>（不硬畫方框）。</summary>
    private static readonly string[] PreferredFamilies =
    [
        "Microsoft JhengHei",
        "Microsoft YaHei",
        "SimSun",
        "PMingLiU",
    ];

    /// <summary>行距（相對於字高的倍數；與 Shared 5×7 字型的 1 + 2/7 ≈ 1.29 同一個量級）。</summary>
    public const float LineHeightRatio = 1.3f;

    private static readonly Lazy<FontFamily?> Family = new(PickFamily);

    /// <summary>目前挑到的字型家族名稱（診斷用；沒有可用字型時為 <c>null</c>）。</summary>
    public static string? SelectedFamily => Family.Value?.Name;

    /// <summary>
    /// 把 <paramref name="text"/> 畫成點陣（白字黑底、取覆蓋值）；依 <see cref="MapDxfText.HorizontalAlign"/>
    /// 與 <see cref="MapDxfText.VerticalAlign"/> 算相對錨點的位移（Y 向上為正，尚未旋轉）。
    /// </summary>
    /// <param name="text">要畫的文字（可含 <c>\n</c> 分行）。</param>
    /// <param name="heightPixels">字高（像素）。</param>
    /// <returns>點陣；沒有可用字型或量不到尺寸時回 <c>null</c>。</returns>
    public static MapDxfTextBitmap? Render(MapDxfText text, double heightPixels)
    {
        if (heightPixels <= 0 || !double.IsFinite(heightPixels) || string.IsNullOrEmpty(text.Text))
        {
            return null;
        }

        var family = Family.Value;
        if (family is null)
        {
            return null;
        }

        var lines = text.Text.Split('\n');
        var em = (float)Math.Max(2, heightPixels);
        var lineHeight = em * LineHeightRatio;

        try
        {
            using var font = new Font(family, em, FontStyle.Regular, GraphicsUnit.Pixel);
            using var format = (StringFormat)StringFormat.GenericTypographic.Clone();
            format.FormatFlags |= StringFormatFlags.NoWrap;

            // 先量測，再配一張剛好大小的點陣（逐行記下寬度：多行的置中／靠右要逐行對齊）。
            var lineWidths = new float[lines.Length];
            var maxWidth = 0f;
            using (var probe = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(probe))
            {
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                for (var i = 0; i < lines.Length; i++)
                {
                    if (lines[i].Length == 0)
                    {
                        continue;
                    }

                    var size = g.MeasureString(lines[i], font, int.MaxValue, format);
                    lineWidths[i] = size.Width;
                    maxWidth = Math.Max(maxWidth, size.Width);
                }
            }

            var width = Math.Max(1, (int)Math.Ceiling(maxWidth));
            var height = Math.Max(1, (int)Math.Ceiling(em + ((lines.Length - 1) * lineHeight)));
            var coverage = new byte[width * height];

            using (var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Black);
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    for (var i = 0; i < lines.Length; i++)
                    {
                        if (lines[i].Length == 0)
                        {
                            continue;
                        }

                        // 每行在自己的行框內對齊：置中／靠右的多行文字不會全部貼左邊。
                        var lineX = text.HorizontalAlign switch
                        {
                            1 or 4 => (maxWidth - lineWidths[i]) / 2,
                            2 => maxWidth - lineWidths[i],
                            _ => 0,
                        };
                        g.DrawString(lines[i], font, Brushes.White, lineX, i * lineHeight, format);
                    }
                }

                var data = bmp.LockBits(
                    new Rectangle(0, 0, width, height),
                    ImageLockMode.ReadOnly,
                    PixelFormat.Format32bppArgb);
                try
                {
                    var row = new byte[Math.Abs(data.Stride)];
                    for (var y = 0; y < height; y++)
                    {
                        Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, row.Length);
                        for (var x = 0; x < width; x++)
                        {
                            coverage[(y * width) + x] = row[x * 4];
                        }
                    }
                }
                finally
                {
                    bmp.UnlockBits(data);
                }
            }

            // 裁到墨跡再對齊：字型框上下有行距與 descender 空間，用字型框對齊會讓「居中」看起來偏下。
            var cropped = new MapDxfTextBitmap(width, height, coverage, 0, 0).CropToInk();
            if (cropped is null)
            {
                return null;
            }

            // 對齊（相對錨點；Y 向上為正）：TopY 是點陣「左上角」的 Y。
            var offsetX = text.HorizontalAlign switch
            {
                1 or 4 => -cropped.Width / 2.0,
                2 => -cropped.Width,
                _ => 0.0,
            };
            var topY = text.VerticalAlign switch
            {
                3 => 0.0,
                2 => cropped.Height / 2.0,
                _ => (double)cropped.Height,
            };

            return cropped with { OffsetX = offsetX, TopY = topY };
        }
        catch (Exception ex) when (ex is ArgumentException or ExternalException or InvalidOperationException)
        {
            // GDI+ 在無桌面工作階段、字型損壞等情況會擲例外：退回 5×7 字型，不讓整張圖匯不進來。
            return null;
        }
    }

    private static FontFamily? PickFamily()
    {
        foreach (var name in PreferredFamilies)
        {
            try
            {
                var family = new FontFamily(name);
                if (family.IsStyleAvailable(FontStyle.Regular))
                {
                    return family;
                }
            }
            catch (ArgumentException)
            {
                // 這台機器沒有這個字型：試下一個。
            }
        }

        return null;
    }
}
